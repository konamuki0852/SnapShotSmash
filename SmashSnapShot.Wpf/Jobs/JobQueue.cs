using System.Collections.ObjectModel;
using System.Threading.Channels;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>同じ対象を扱うジョブがすでにあるため投入できないことを表す。</summary>
public sealed class JobConflictException(string key)
    : InvalidOperationException($"同じ対象を処理中のため、いまは実行できません（{key}）。")
{
    /// <summary>重なった対象のキー。</summary>
    public string Key { get; } = key;
}

/// <summary>
/// 解析・保存・書き出し・投稿・再判定・取り込みを裏で実行するキュー（PRC-19・FN-27）。
/// 種類ごとにレーンを持ち、各レーンは同時 1 件を投入順に実行する（異なる種類は並行）。
/// ジョブの状態・進捗・一覧の変更は、生成時に渡した UI の同期コンテキストへ中継する（null なら呼び出しスレッドで即時）。
/// </summary>
public sealed class JobQueue : IDisposable
{
    /// <summary>履歴に残す件数。</summary>
    public const int DefaultHistoryLimit = 50;

    private readonly SynchronizationContext? _ui;
    private readonly int _historyLimit;
    private readonly Dictionary<JobKind, Channel<Job>> _lanes = [];
    private readonly List<Task> _workers = [];
    private readonly HashSet<string> _busyKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private long _nextId;

    public JobQueue(SynchronizationContext? uiContext = null, int historyLimit = DefaultHistoryLimit)
    {
        _ui = uiContext;
        _historyLimit = historyLimit;
        foreach (var kind in Enum.GetValues<JobKind>())
        {
            var lane = Channel.CreateUnbounded<Job>(new UnboundedChannelOptions { SingleReader = true });
            _lanes[kind] = lane;
            _workers.Add(Task.Run(() => RunLaneAsync(lane.Reader)));
        }
    }

    /// <summary>待機中・実行中のジョブ（投入順）。</summary>
    public ObservableCollection<Job> Active { get; } = [];

    /// <summary>終わったジョブ（新しい順・最大 <see cref="DefaultHistoryLimit"/> 件）。</summary>
    public ObservableCollection<Job> History { get; } = [];

    /// <summary>ジョブが終わった（完了・失敗・中止）。UI の同期コンテキスト上で呼ばれる。</summary>
    public event EventHandler<Job>? JobFinished;

    /// <summary>
    /// ジョブを投入する。<paramref name="keys"/> のどれかを扱うジョブが待機中・実行中なら <see cref="JobConflictException"/>。
    /// </summary>
    public Job Enqueue(JobKind kind, string title, string target, IReadOnlyCollection<string> keys,
        Func<JobContext, Task<object?>> body)
    {
        Job job;
        lock (_gate)
        {
            var busy = keys.FirstOrDefault(_busyKeys.Contains);
            if (busy is not null)
            {
                throw new JobConflictException(busy);
            }

            _busyKeys.UnionWith(keys);
            job = new Job(++_nextId, kind, title, target, keys, body);
        }

        Post(() => Active.Add(job));
        _lanes[kind].Writer.TryWrite(job);
        return job;
    }

    /// <summary>そのキーを扱うジョブが待機中・実行中か。</summary>
    public bool IsBusy(string key)
    {
        lock (_gate)
        {
            return _busyKeys.Contains(key);
        }
    }

    /// <summary>ジョブを中止する。待機中ならすぐ中止、実行中なら中止の合図を送る（本体が後片付けして終わる）。</summary>
    public void Cancel(Job job)
    {
        bool cancelNow;
        lock (_gate)
        {
            cancelNow = job.Phase == JobPhase.Queued;
            if (cancelNow)
            {
                job.Phase = JobPhase.Finished;
            }
        }

        job.RequestCancel();
        if (cancelNow)
        {
            Finish(job, JobState.Canceled, null, null);
        }
    }

    /// <summary>失敗・中止したジョブを同じ内容で投入し直す。</summary>
    public Job Retry(Job job) => Enqueue(job.Kind, job.Title, job.Target, job.Keys, job.Body);

    /// <summary>待機中・実行中のすべてのジョブを中止する。</summary>
    public void CancelAll()
    {
        foreach (var job in Snapshot())
        {
            Cancel(job);
        }
    }

    /// <summary>すべて中止し、後片付けを最大 <paramref name="wait"/> 待つ（アプリ終了時）。</summary>
    public async Task ShutdownAsync(TimeSpan wait)
    {
        var running = Snapshot();
        CancelAll();
        foreach (var lane in _lanes.Values)
        {
            lane.Writer.TryComplete();
        }

        await Task.WhenAny(Task.WhenAll(running.Select(j => j.Completion)), Task.Delay(wait)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        foreach (var lane in _lanes.Values)
        {
            lane.Writer.TryComplete();
        }
    }

    private async Task RunLaneAsync(ChannelReader<Job> reader)
    {
        await foreach (var job in reader.ReadAllAsync().ConfigureAwait(false))
        {
            lock (_gate)
            {
                if (job.Phase != JobPhase.Queued)
                {
                    continue; // 待機中に中止された
                }

                job.Phase = JobPhase.Running;
            }

            Post(() => job.State = JobState.Running);
            var context = new JobContext(job.Token, new CallbackProgress<JobProgress>(p => Post(() => job.Progress = p)));
            try
            {
                var result = await job.Body(context).ConfigureAwait(false);
                Finish(job, JobState.Completed, null, result);
            }
            catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
            {
                Finish(job, JobState.Canceled, null, null);
            }
            catch (Exception ex)
            {
                AppLog.Error($"Job[{job.Title}] {job.Target}", ex);
                Finish(job, JobState.Failed, ex, null);
            }
        }
    }

    private void Finish(Job job, JobState state, Exception? error, object? result)
    {
        lock (_gate)
        {
            job.Phase = JobPhase.Finished;
            _busyKeys.ExceptWith(job.Keys);
        }

        Post(() =>
        {
            job.Result = result;
            job.Error = error;
            job.FinishedAt = DateTime.Now;
            job.State = state;
            Active.Remove(job);
            History.Insert(0, job);
            while (History.Count > _historyLimit)
            {
                History.RemoveAt(History.Count - 1);
            }

            JobFinished?.Invoke(this, job);
            job.SignalFinished();
        });
    }

    private List<Job> Snapshot()
    {
        var jobs = new List<Job>();
        Send(() => jobs.AddRange(Active));
        return jobs;
    }

    private void Post(Action action)
    {
        if (_ui is null)
        {
            lock (Active)
            {
                action();
            }
        }
        else
        {
            _ui.Post(_ => action(), null);
        }
    }

    private void Send(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui)
        {
            lock (Active)
            {
                action();
            }
        }
        else
        {
            _ui.Send(_ => action(), null);
        }
    }

    /// <summary>報告をそのまま渡す <see cref="IProgress{T}"/>（<see cref="Progress{T}"/> と違い生成時のコンテキストを捕まえない）。</summary>
    private sealed class CallbackProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
