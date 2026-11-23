using System.IO;
using System.Windows.Media.Imaging;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// サムネイルを UI スレッド外で読み込み、覚えておく（PRC-22 (3)・NFR-13）。
/// 合計が <see cref="MemoryLimit"/> を超えたら、使っていない時間が長いものから忘れる。
/// 覚えている画像は、前回から <see cref="RecheckAfter"/> 以上たっていれば更新日時を確かめ、変わっていれば読み直す。
/// </summary>
public sealed class ThumbnailCache
{
    /// <summary>覚えておくサムネイルの合計の既定（240px 幅で約 500 枚）。</summary>
    public const long DefaultMemoryLimit = 64L * 1024 * 1024;

    /// <summary>更新日時を確かめ直すまでの間隔。</summary>
    public static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _lru = []; // 先頭ほど最近使った
    private readonly Dictionary<Key, Task<BitmapSource?>> _loading = [];
    private readonly Func<DateTime> _now;
    private long _bytes;

    /// <param name="memoryLimit">覚えておく合計の上限（バイト）。</param>
    /// <param name="now">今の時刻（テストで差し替える）。</param>
    public ThumbnailCache(long memoryLimit = DefaultMemoryLimit, Func<DateTime>? now = null)
    {
        MemoryLimit = memoryLimit;
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>アプリ全体で使う 1 つ。</summary>
    public static ThumbnailCache Shared { get; } = new();

    public long MemoryLimit { get; }

    /// <summary>覚えている枚数。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>覚えている画像の合計（バイト。展開後の画素の大きさ）。</summary>
    public long Bytes
    {
        get
        {
            lock (_gate)
            {
                return _bytes;
            }
        }
    }

    /// <summary>覚えている枚数・大きさが変わった（どのスレッドからも呼ばれる）。</summary>
    public event EventHandler? Changed;

    /// <summary>覚えている画像（無ければ null）。ディスクは読まない。</summary>
    public BitmapSource? TryGet(string path, int decodeWidth)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(new Key(path, decodeWidth), out var node))
            {
                return null;
            }

            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Image;
        }
    }

    /// <summary>
    /// UI スレッド外で読み込む（覚えていて新しければそれを返す。古ければ更新日時を確かめ、変わっていれば読み直す）。
    /// 無い・読めない画像は null。同じ画像の読み込みは同時に 1 回だけ。
    /// </summary>
    public Task<BitmapSource?> LoadAsync(string path, int decodeWidth)
    {
        var key = new Key(path, decodeWidth);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node) && _now() - node.Value.CheckedAt < RecheckAfter)
            {
                return Task.FromResult<BitmapSource?>(node.Value.Image);
            }

            if (_loading.TryGetValue(key, out var running))
            {
                return running;
            }

            var task = Task.Run(() => Load(key));
            _loading[key] = task;
            return task;
        }
    }

    /// <summary>覚えている画像をすべて忘れる（表示中の画像はそのまま。次に表示するときに読み直す）。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lru.Clear();
            _bytes = 0;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private BitmapSource? Load(Key key)
    {
        try
        {
            var writeTime = File.Exists(key.Path) ? File.GetLastWriteTimeUtc(key.Path) : (DateTime?)null;
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var node) && writeTime == node.Value.WriteTime)
                {
                    node.Value.CheckedAt = _now();
                    return node.Value.Image;
                }
            }

            var image = writeTime is null ? null : Decode(key.Path, key.DecodeWidth);
            Store(key, image, writeTime);
            return image;
        }
        finally
        {
            lock (_gate)
            {
                _loading.Remove(key);
            }
        }
    }

    private void Store(Key key, BitmapSource? image, DateTime? writeTime)
    {
        lock (_gate)
        {
            if (_entries.Remove(key, out var old))
            {
                _lru.Remove(old);
                _bytes -= old.Value.Bytes;
            }

            if (image is not null)
            {
                var entry = new Entry(key, image, writeTime, SizeOf(image)) { CheckedAt = _now() };
                _entries[key] = _lru.AddFirst(entry);
                _bytes += entry.Bytes;
                while (_bytes > MemoryLimit && _lru.Last is { } last && last != _lru.First)
                {
                    _lru.RemoveLast();
                    _entries.Remove(last.Value.Key);
                    _bytes -= last.Value.Bytes;
                }
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>指定の幅に縮めて展開し、凍結した画像（どのスレッドでも使える）。無い・壊れていれば null。</summary>
    internal static BitmapSource? Decode(string path, int decodeWidth)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // ファイルのロックを残さない
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.DecodePixelWidth = decodeWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static long SizeOf(BitmapSource image) => (long)image.PixelWidth * image.PixelHeight * Math.Max(1, (image.Format.BitsPerPixel + 7) / 8);

    private readonly record struct Key(string Path, int DecodeWidth);

    private sealed class Entry(Key key, BitmapSource image, DateTime? writeTime, long bytes)
    {
        public Key Key { get; } = key;

        public BitmapSource Image { get; } = image;

        public DateTime? WriteTime { get; } = writeTime;

        public long Bytes { get; } = bytes;

        public DateTime CheckedAt { get; set; }
    }
}
