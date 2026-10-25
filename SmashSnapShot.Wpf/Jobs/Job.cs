using CommunityToolkit.Mvvm.ComponentModel;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>ジョブの種類（種類ごとにレーンが分かれ、同時 1 件ずつ実行する）。</summary>
public enum JobKind
{
    Analyze,
    Save,
    Render,
    Upload,
    Rejudge,
    Import,
}

/// <summary>ジョブの状態。</summary>
public enum JobState
{
    Queued,
    Running,
    Completed,
    Failed,
    Canceled,
}

/// <summary>ジョブの進み具合（割合 0〜1・段階名・件数・残り目安）。</summary>
public sealed record JobProgress(double? Fraction, string? Stage = null, int? Current = null, int? Total = null, TimeSpan? Remaining = null);

/// <summary>ジョブ本体に渡す実行の文脈（中止の合図と進捗の報告口）。</summary>
public sealed class JobContext(CancellationToken token, IProgress<JobProgress> progress)
{
    /// <summary>中止の合図。</summary>
    public CancellationToken Token { get; } = token;

    /// <summary>進捗の報告口（UI スレッドへはキューが中継する）。</summary>
    public IProgress<JobProgress> Progress { get; } = progress;
}

/// <summary>
/// 裏で進む処理 1 件（PRC-19）。状態・進捗は画面に束縛できるよう変更通知する（変更は UI スレッドで行われる）。
/// </summary>
public sealed partial class Job : ObservableObject
{
    private readonly CancellationTokenSource _cts = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Job(long id, JobKind kind, string title, string target, IReadOnlyCollection<string> keys,
        Func<JobContext, Task<object?>> body)
    {
        Id = id;
        Kind = kind;
        Title = title;
        Target = target;
        Keys = keys;
        Body = body;
        CreatedAt = DateTime.Now;
    }

    /// <summary>キュー内で一意の番号（投入順）。</summary>
    public long Id { get; }

    public JobKind Kind { get; }

    /// <summary>種類の表示名（例「解析」）。</summary>
    public string Title { get; }

    /// <summary>対象の表示名（例「2026-10-11 20-37-45.mp4」）。</summary>
    public string Target { get; }

    /// <summary>重複を防ぐ対象のキー（試合 ID・ファイルパス等）。</summary>
    public IReadOnlyCollection<string> Keys { get; }

    public DateTime CreatedAt { get; }

    /// <summary>状態（キューが UI スレッドで書き換える）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFinished))]
    private JobState state = JobState.Queued;

    /// <summary>進み具合（キューが UI スレッドで書き換える）。</summary>
    [ObservableProperty]
    private JobProgress? progress;

    /// <summary>失敗の原因（失敗時のみ）。</summary>
    [ObservableProperty]
    private Exception? error;

    /// <summary>ジョブ本体が返した結果（完了時のみ）。</summary>
    public object? Result { get; internal set; }

    public DateTime? FinishedAt { get; internal set; }

    /// <summary>終わったか（完了・失敗・中止）。</summary>
    public bool IsFinished => State is JobState.Completed or JobState.Failed or JobState.Canceled;

    /// <summary>終わると完了するタスク（失敗・中止でも例外にしない）。</summary>
    public Task Completion => _completion.Task;

    internal Func<JobContext, Task<object?>> Body { get; }

    internal CancellationToken Token => _cts.Token;

    /// <summary>キューの内部の段階（UI スレッドを待たずに判断するため、表示用の状態とは別に持つ）。</summary>
    internal JobPhase Phase { get; set; } = JobPhase.Queued;

    internal void RequestCancel() => _cts.Cancel();

    internal void SignalFinished() => _completion.TrySetResult();
}

/// <summary>ジョブキュー内部の段階。</summary>
internal enum JobPhase
{
    Queued,
    Running,
    Finished,
}
