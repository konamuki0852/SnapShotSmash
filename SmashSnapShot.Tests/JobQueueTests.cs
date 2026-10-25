using SmashSnapShot.Wpf.Jobs;

namespace SmashSnapShot.Tests;

/// <summary>ジョブキューの状態遷移・同時実行数・中止・重複防止・履歴の検証（TC-19a〜c）。</summary>
public sealed class JobQueueTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly JobQueue _queue = new();

    public void Dispose() => _queue.Dispose();

    [Fact]
    public async Task Same_kind_runs_one_at_a_time_in_order()
    {
        var running = 0;
        var maxRunning = 0;
        var order = new List<int>();
        var gate = new object();

        Func<JobContext, Task<object?>> Body(int n) => async _ =>
        {
            lock (gate)
            {
                running++;
                maxRunning = Math.Max(maxRunning, running);
                order.Add(n);
            }

            await Task.Delay(30);
            lock (gate)
            {
                running--;
            }

            return n;
        };

        var jobs = Enumerable.Range(1, 3).Select(n => _queue.Enqueue(JobKind.Analyze, "解析", $"{n}", [], Body(n))).ToList();
        await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(Timeout);

        Assert.Equal(1, maxRunning);
        Assert.Equal([1, 2, 3], order);
        Assert.All(jobs, j => Assert.Equal(JobState.Completed, j.State));
        Assert.Equal([1, 2, 3], jobs.Select(j => (int)j.Result!));
    }

    [Fact]
    public async Task Different_kinds_run_in_parallel()
    {
        var analyzeStarted = new TaskCompletionSource();
        var saveStarted = new TaskCompletionSource();

        var analyze = _queue.Enqueue(JobKind.Analyze, "解析", "a", [], async _ =>
        {
            analyzeStarted.SetResult();
            await saveStarted.Task; // 保存が並行して始まらないと終わらない
            return null;
        });
        var save = _queue.Enqueue(JobKind.Save, "保存", "a", [], async _ =>
        {
            saveStarted.SetResult();
            await analyzeStarted.Task;
            return null;
        });

        await Task.WhenAll(analyze.Completion, save.Completion).WaitAsync(Timeout);
        Assert.Equal((JobState.Completed, JobState.Completed), (analyze.State, save.State));
    }

    [Fact]
    public async Task Cancel_queued_job_skips_body_and_running_job_runs_cleanup()
    {
        var cleanedUp = false;
        var started = new TaskCompletionSource();
        var running = _queue.Enqueue(JobKind.Render, "書き出し", "1", [], async ctx =>
        {
            try
            {
                started.SetResult();
                await Task.Delay(System.Threading.Timeout.Infinite, ctx.Token);
                return null;
            }
            finally
            {
                cleanedUp = true;
            }
        });
        var queuedRan = false;
        var queued = _queue.Enqueue(JobKind.Render, "書き出し", "2", [], _ =>
        {
            queuedRan = true;
            return Task.FromResult<object?>(null);
        });
        await started.Task.WaitAsync(Timeout);

        _queue.Cancel(queued);
        Assert.Equal(JobState.Canceled, queued.State);
        _queue.Cancel(running);
        await running.Completion.WaitAsync(Timeout);

        Assert.Equal(JobState.Canceled, running.State);
        Assert.True(cleanedUp);
        await Task.Delay(50);
        Assert.False(queuedRan);
        Assert.Empty(_queue.Active);
    }

    [Fact]
    public async Task Failure_is_recorded_queue_continues_and_retry_reruns()
    {
        var attempts = 0;
        var failing = _queue.Enqueue(JobKind.Upload, "投稿", "s", [], _ =>
        {
            attempts++;
            return attempts == 1 ? throw new InvalidOperationException("boom") : Task.FromResult<object?>("ok");
        });
        var next = _queue.Enqueue(JobKind.Upload, "投稿", "t", [], _ => Task.FromResult<object?>(null));
        await Task.WhenAll(failing.Completion, next.Completion).WaitAsync(Timeout);

        Assert.Equal(JobState.Failed, failing.State);
        Assert.IsType<InvalidOperationException>(failing.Error);
        Assert.Equal(JobState.Completed, next.State);

        var retried = _queue.Retry(failing);
        await retried.Completion.WaitAsync(Timeout);
        Assert.Equal((JobState.Completed, "ok"), (retried.State, retried.Result));
    }

    [Fact]
    public async Task Same_target_is_rejected_until_finished()
    {
        var release = new TaskCompletionSource();
        var first = _queue.Enqueue(JobKind.Save, "保存", "a", ["match:1", "C:\\x.mp4"], async _ =>
        {
            await release.Task;
            return null;
        });

        Assert.True(_queue.IsBusy("c:\\X.MP4"));
        var ex = Assert.Throws<JobConflictException>(() => _queue.Enqueue(JobKind.Rejudge, "判定し直す", "a", ["match:1"], _ => Task.FromResult<object?>(null)));
        Assert.Equal("match:1", ex.Key);

        release.SetResult();
        await first.Completion.WaitAsync(Timeout);
        Assert.False(_queue.IsBusy("match:1"));
        var second = _queue.Enqueue(JobKind.Rejudge, "判定し直す", "a", ["match:1"], _ => Task.FromResult<object?>(null));
        await second.Completion.WaitAsync(Timeout);
        Assert.Equal(JobState.Completed, second.State);
    }

    [Fact]
    public async Task History_keeps_newest_fifty_and_events_and_progress_are_relayed()
    {
        var finished = 0;
        _queue.JobFinished += (_, _) => Interlocked.Increment(ref finished);
        var progressSeen = _queue.Enqueue(JobKind.Import, "取り込み", "v1", [], ctx =>
        {
            ctx.Progress.Report(new JobProgress(0.5, "試合", 5, 10));
            return Task.FromResult<object?>(null);
        });
        await progressSeen.Completion.WaitAsync(Timeout);
        Assert.Equal(new JobProgress(0.5, "試合", 5, 10), progressSeen.Progress);

        var jobs = Enumerable.Range(1, 60)
            .Select(n => _queue.Enqueue(JobKind.Analyze, "解析", $"{n}", [], _ => Task.FromResult<object?>(null)))
            .ToList();
        await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(Timeout);

        Assert.Equal(JobQueue.DefaultHistoryLimit, _queue.History.Count);
        Assert.Same(jobs[^1], _queue.History[0]);
        Assert.Equal(61, finished);
        Assert.True(jobs[^1].IsFinished);
    }

    [Fact]
    public async Task Shutdown_cancels_everything()
    {
        var job = _queue.Enqueue(JobKind.Analyze, "解析", "a", [], async ctx =>
        {
            await Task.Delay(System.Threading.Timeout.Infinite, ctx.Token);
            return null;
        });
        while (job.State != JobState.Running)
        {
            await Task.Delay(5);
        }

        await _queue.ShutdownAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(JobState.Canceled, job.State);
    }
}
