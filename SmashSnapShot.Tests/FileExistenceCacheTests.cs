using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>ファイルの有無の記憶（TC-25a。PRC-22 (2)・NFR-13）。</summary>
public sealed class FileExistenceCacheTests
{
    private const string Clip = @"G:\録画\試合_001.mp4";

    private DateTime _now = new(2026, 11, 23, 12, 0, 0);

    /// <summary>Post を溜めておき、テストが好きなときに流す同期コンテキスト（UI スレッドの代わり）。</summary>
    private sealed class QueueContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_posted)
            {
                _posted.Enqueue((d, state));
            }
        }

        /// <summary>溜まった通知が <paramref name="count"/> 件になるまで待ってから流す。</summary>
        public void Drain(int count = 1)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (true)
            {
                lock (_posted)
                {
                    if (_posted.Count >= count)
                    {
                        while (_posted.TryDequeue(out var item))
                        {
                            item.Callback(item.State);
                        }

                        return;
                    }
                }

                Assert.True(DateTime.UtcNow < until, "確かめ終わらなかった");
                Thread.Sleep(5);
            }
        }
    }

    [Fact]
    public void Unknown_file_is_assumed_to_exist_without_waiting_for_a_slow_drive()
    {
        using var release = new ManualResetEventSlim();
        var context = new QueueContext();
        var cache = new FileExistenceCache(context, _ =>
        {
            release.Wait(TimeSpan.FromSeconds(10)); // 止まったドライブを起こしているあいだ
            return false;
        });

        var started = DateTime.UtcNow;
        var exists = cache.ExistsOrAssume(Clip);

        Assert.True(exists);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1));
        Assert.Null(cache.Known(Clip));
        release.Set();
    }

    [Fact]
    public void Missing_file_is_reported_once_the_check_finishes()
    {
        var context = new QueueContext();
        var cache = new FileExistenceCache(context, _ => false, () => _now);
        var changed = new List<string>();
        cache.Changed += (_, path) => changed.Add(path);

        cache.ExistsOrAssume(Clip);
        context.Drain();

        Assert.Equal([Clip], changed);
        Assert.False(cache.ExistsOrAssume(Clip));
    }

    [Fact]
    public void Existing_file_does_not_raise_a_change()
    {
        var context = new QueueContext();
        var cache = new FileExistenceCache(context, _ => true, () => _now);
        var changed = 0;
        cache.Changed += (_, _) => changed++;

        cache.ExistsOrAssume(Clip);
        context.Drain();

        Assert.Equal(0, changed);
        Assert.True(cache.Known(Clip));
    }

    [Fact]
    public void File_is_rechecked_only_after_the_interval()
    {
        var checks = 0;
        var exists = true;
        var cache = new FileExistenceCache(null, _ =>
        {
            checks++;
            return exists;
        }, () => _now);
        var changed = 0;
        cache.Changed += (_, _) => changed++;

        cache.ExistsOrAssume(Clip);
        exists = false;
        _now += FileExistenceCache.RecheckAfter - TimeSpan.FromSeconds(1);
        Assert.True(cache.ExistsOrAssume(Clip));
        Assert.Equal(1, checks);

        _now += TimeSpan.FromSeconds(1);
        Assert.False(cache.ExistsOrAssume(Clip));
        Assert.Equal(2, checks);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Same_path_is_not_checked_twice_at_the_same_time()
    {
        using var release = new ManualResetEventSlim();
        var checks = 0;
        var context = new QueueContext();
        var cache = new FileExistenceCache(context, _ =>
        {
            Interlocked.Increment(ref checks);
            release.Wait(TimeSpan.FromSeconds(10));
            return true;
        }, () => _now);

        cache.Request(Clip);
        _now += TimeSpan.FromMinutes(1);
        cache.Request(Clip);
        release.Set();
        context.Drain();

        Assert.Equal(1, checks);
    }

    [Fact]
    public void Without_a_context_the_file_is_checked_on_the_spot()
    {
        var cache = new FileExistenceCache(null, _ => false);

        Assert.False(cache.ExistsOrAssume(Clip));
    }
}
