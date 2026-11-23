using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 試合・ショートのファイルの有無を UI スレッド外で調べて覚える（PRC-22 (2)・NFR-13）。
/// 試合ファイルは外付けドライブにあることが多く、止まったドライブを起こすあいだ UI スレッドが固まるため、
/// 画面の表示・ボタンの可否の判定ではディスクを読まない。分からないあいだは「あり」とみなし、違っていれば <see cref="Changed"/> で知らせる。
/// </summary>
public sealed class FileExistenceCache
{
    /// <summary>ファイルの有無を確かめ直すまでの間隔。</summary>
    public static readonly TimeSpan RecheckAfter = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SynchronizationContext? _context;
    private readonly Func<string, bool> _exists;
    private readonly Func<DateTime> _now;

    /// <param name="context">結果を知らせる UI の同期コンテキスト。null ならその場で確かめる（テスト）。</param>
    /// <param name="exists">ファイルの有無を確かめる処理（既定は <see cref="File.Exists(string?)"/>）。</param>
    /// <param name="now">今の時刻（テストで差し替える）。</param>
    public FileExistenceCache(SynchronizationContext? context, Func<string, bool>? exists = null, Func<DateTime>? now = null)
    {
        _context = context;
        _exists = exists ?? File.Exists;
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>その場で確かめる（UI スレッドの外で使う・テストの既定）。</summary>
    public static FileExistenceCache Synchronous { get; } = new(null);

    /// <summary>結果が変わったパス（覚えていた値、または「あり」とみなした値と違った）。UI の同期コンテキストで呼ばれる。</summary>
    public event EventHandler<string>? Changed;

    /// <summary>覚えている結果（まだ確かめていなければ null）。確かめ直しはしない。</summary>
    public bool? Known(string path)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(path, out var entry) ? entry.Exists : null;
        }
    }

    /// <summary>
    /// ファイルがあるか。覚えている結果を返し（分からなければ「あり」）、古ければ UI スレッド外で確かめ直す。呼び出しは待たない。
    /// </summary>
    public bool ExistsOrAssume(string path)
    {
        Request(path);
        return Known(path) ?? true;
    }

    /// <summary>前回から <see cref="RecheckAfter"/> 以上たっていれば確かめ直す（同じパスは同時に 1 回だけ）。</summary>
    public void Request(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var now = _now();
        lock (_gate)
        {
            if (_entries.TryGetValue(path, out var entry) && (entry.Pending || (entry.Exists is not null && now - entry.CheckedAt < RecheckAfter)))
            {
                return;
            }

            _entries[path] = new Entry(entry?.Exists, entry?.CheckedAt ?? DateTime.MinValue, Pending: true);
        }

        if (_context is null)
        {
            Complete(path, Check(path));
            return;
        }

        _ = Task.Run(() =>
        {
            var exists = Check(path);
            _context.Post(_ => Complete(path, exists), null);
        });
    }

    /// <summary>覚えている結果をすべて忘れる。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    private bool Check(string path)
    {
        try
        {
            return _exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Complete(string path, bool exists)
    {
        bool changed;
        lock (_gate)
        {
            var before = _entries.TryGetValue(path, out var entry) ? entry.Exists : null;
            _entries[path] = new Entry(exists, _now(), Pending: false);
            changed = (before ?? true) != exists;
        }

        if (changed)
        {
            Changed?.Invoke(this, path);
        }
    }

    private sealed record Entry(bool? Exists, DateTime CheckedAt, bool Pending);
}
