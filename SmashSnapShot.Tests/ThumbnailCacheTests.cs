using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>サムネイルの記憶（TC-25b。PRC-22 (3)・NFR-13）。</summary>
public sealed class ThumbnailCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));

    private DateTime _now = new(2026, 11, 23, 12, 0, 0);

    public ThumbnailCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestFolders.Delete(_dir);

    private string Png(string name, Color color, int width = 320, int height = 180)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        var path = Path.Combine(_dir, name);
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        return path;
    }

    private ThumbnailCache Create(long limit = ThumbnailCache.DefaultMemoryLimit) => new(limit, () => _now);

    [Fact]
    public async Task Loaded_thumbnail_is_remembered_and_decoded_to_the_width()
    {
        var path = Png("a.png", Colors.Red);
        var cache = Create();

        var first = await cache.LoadAsync(path, 240);
        var second = await cache.LoadAsync(path, 240);

        Assert.NotNull(first);
        Assert.Equal(240, first.PixelWidth);
        Assert.Same(first, second);
        Assert.Same(first, cache.TryGet(path, 240));
        Assert.Null(cache.TryGet(path, 480)); // 幅ごとに別に覚える
        Assert.Equal(1, cache.Count);
        Assert.True(cache.Bytes > 0);
    }

    [Fact]
    public async Task Rewritten_image_is_reloaded_after_the_interval()
    {
        var path = Png("a.png", Colors.Red);
        var cache = Create();
        var first = await cache.LoadAsync(path, 240);

        Png("a.png", Colors.Blue);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Assert.Same(first, await cache.LoadAsync(path, 240)); // 間隔の内は確かめない

        _now += ThumbnailCache.RecheckAfter;
        var reloaded = await cache.LoadAsync(path, 240);

        Assert.NotSame(first, reloaded);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task Unchanged_image_is_not_decoded_again_after_the_interval()
    {
        var path = Png("a.png", Colors.Red);
        var cache = Create();
        var first = await cache.LoadAsync(path, 240);

        _now += ThumbnailCache.RecheckAfter;

        Assert.Same(first, await cache.LoadAsync(path, 240));
    }

    [Fact]
    public async Task Least_recently_used_thumbnails_are_forgotten_over_the_limit()
    {
        var paths = Enumerable.Range(0, 5).Select(i => Png($"{i}.png", Colors.Green)).ToList();
        var one = (await Create().LoadAsync(paths[0], 240))!;
        var size = (long)one.PixelWidth * one.PixelHeight * 4;
        var cache = Create(size * 3);

        foreach (var path in paths.Take(3))
        {
            await cache.LoadAsync(path, 240);
        }

        cache.TryGet(paths[0], 240); // 0 を使ったので、いちばん古いのは 1
        await cache.LoadAsync(paths[3], 240);
        await cache.LoadAsync(paths[4], 240);

        Assert.Equal(3, cache.Count);
        Assert.True(cache.Bytes <= cache.MemoryLimit);
        Assert.NotNull(cache.TryGet(paths[0], 240));
        Assert.Null(cache.TryGet(paths[1], 240));
        Assert.Null(cache.TryGet(paths[2], 240));
    }

    [Fact]
    public async Task Clear_forgets_everything_and_reports_the_change()
    {
        var cache = Create();
        await cache.LoadAsync(Png("a.png", Colors.Red), 240);
        var changed = 0;
        cache.Changed += (_, _) => changed++;

        cache.Clear();

        Assert.Equal((0, 0L), (cache.Count, cache.Bytes));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Missing_or_broken_image_yields_nothing()
    {
        var broken = Path.Combine(_dir, "broken.png");
        await File.WriteAllBytesAsync(broken, [1, 2, 3]);
        var cache = Create();

        Assert.Null(await cache.LoadAsync(Path.Combine(_dir, "無い.png"), 240));
        Assert.Null(await cache.LoadAsync(broken, 240));
        Assert.Equal(0, cache.Count);
    }
}
