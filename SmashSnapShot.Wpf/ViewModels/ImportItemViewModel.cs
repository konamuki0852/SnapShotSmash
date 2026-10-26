using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>取り込み行（録画 1 本）の状態（画面設計書 図 5-2）。</summary>
public enum ImportState
{
    Waiting,
    Analyzing,
    PendingReview,
    Saving,
    Saved,
    Failed,
    Canceled,
}

/// <summary>
/// 取り込み行（SCR-14-I05・I06）。今回の起動中に取り込んだ録画は解析ジョブの状態を映し、解析結果（確認待ちの間だけ）を持つ。
/// 試合 DB にある保存済みの録画も同じ行として出す。
/// </summary>
public sealed partial class ImportItemViewModel : ObservableObject
{
    private readonly List<SaveItem> _saved = [];
    private Job? _job;
    private IReadOnlyList<SaveItem> _saving = [];
    private MatchRepository? _matches;

    /// <summary>今回の起動中に取り込む録画の行。</summary>
    public ImportItemViewModel(string path, long? sizeBytes)
    {
        Path = path;
        FileName = System.IO.Path.GetFileName(path);
        SizeBytes = sizeBytes;
        IsSession = true;
    }

    private ImportItemViewModel(RecentRecording saved)
    {
        Path = saved.Path ?? saved.Name;
        FileName = saved.Path is null ? saved.Name : System.IO.Path.GetFileName(saved.Path);
        SizeBytes = saved.SizeBytes;
        durationSec = saved.DurationSec;
        RecordingId = saved.Id;
        state = ImportState.Saved;
        summaryText = ImportDisplay.SavedSummary(saved.Matches, saved.Wins, saved.Losses);
    }

    /// <summary>試合 DB にある保存済みの録画の行。</summary>
    public static ImportItemViewModel FromSaved(RecentRecording saved) => new(saved);

    /// <summary>録画のパス（元の録画が分からない v1.x の録画は録画名）。</summary>
    public string Path { get; }

    public string FileName { get; }

    public long? SizeBytes { get; }

    /// <summary>今回の起動中に取り込んだ行か（false は試合 DB から読んだ保存済みの行）。</summary>
    public bool IsSession { get; }

    /// <summary>保存済みの録画の ID（「ライブラリで見る」で絞り込む）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenLibrary))]
    private long? recordingId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetaText))]
    private double? durationSec;

    public string MetaText => ImportDisplay.Meta(SizeBytes, DurationSec);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLabel), nameof(IsBusy), nameof(CanCancel), nameof(CanReview), nameof(CanOpenLibrary),
        nameof(CanRetry), nameof(CanRemove))]
    private ImportState state = ImportState.Waiting;

    /// <summary>解析・保存の進み具合（0〜1）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLabel))]
    private double progress;

    /// <summary>進行中の補足（「あと約 1 分 ・ 解析中も他の作業を続けられます」）。</summary>
    [ObservableProperty]
    private string? progressText;

    /// <summary>結果の要約（「52 試合を検出（30 勝 21 敗 1 判定不可）」）や失敗の理由。</summary>
    [ObservableProperty]
    private string? summaryText;

    /// <summary>解析結果（確認待ちの間だけ持つ。作業ファイルは捨てるときに消す）。</summary>
    public AnalysisResult? Analysis { get; private set; }

    /// <summary>この行の進行中のジョブ。</summary>
    public Job? Job => _job;

    /// <summary>この起動中に保存し終えた区間（<see cref="AnalyzedSegment.Index"/>）。確認画面で「保存済み」にする。</summary>
    public IReadOnlySet<int> SavedSegmentIndices => _saved.Select(s => s.Segment.Index).ToHashSet();

    /// <summary>確認画面（確認中の修正を、画面を離れても保つ）。解析し直すと捨てる。</summary>
    public ReviewPageViewModel? Review { get; set; }

    public string StateLabel => State switch
    {
        ImportState.Waiting => "解析待ち",
        ImportState.Analyzing => $"解析中 {JobDisplay.Percent(Progress)}%",
        ImportState.PendingReview => "確認待ち",
        ImportState.Saving => $"保存中 {JobDisplay.Percent(Progress)}%",
        ImportState.Saved => "保存済み",
        ImportState.Failed => "失敗",
        _ => "中止",
    };

    public bool IsBusy => State is ImportState.Waiting or ImportState.Analyzing or ImportState.Saving;

    public bool CanCancel => IsBusy;

    public bool CanReview => State == ImportState.PendingReview;

    public bool CanOpenLibrary => State == ImportState.Saved && RecordingId is not null;

    public bool CanRetry => State is ImportState.Failed or ImportState.Canceled;

    public bool CanRemove => State is ImportState.Saved or ImportState.Failed or ImportState.Canceled;

    /// <summary>解析ジョブを結びつける（解析し直すときは前の解析結果を捨てる）。</summary>
    internal void AttachAnalysis(Job job)
    {
        DetachJob();
        DiscardAnalysis();
        _saved.Clear();
        Review = null;
        _job = job;
        State = ImportState.Waiting;
        Progress = 0;
        ProgressText = null;
        SummaryText = null;
        job.PropertyChanged += OnAnalysisJobChanged;
        SyncAnalysis(job);
    }

    /// <summary>解析結果の作業ファイルを消して手放す（行を外すとき・解析し直すとき）。</summary>
    internal void DiscardAnalysis()
    {
        Analysis?.Cleanup();
        Analysis = null;
    }

    /// <summary>保存ジョブを結びつける（PRC-05）。終わったら保存できた試合を記録し、全部保存できたら「保存済み」にする。</summary>
    internal void AttachSave(Job job, IReadOnlyList<SaveItem> items, MatchRepository? matches)
    {
        DetachJob();
        _job = job;
        _saving = items;
        _matches = matches;
        State = ImportState.Saving;
        Progress = 0;
        SummaryText = null;
        ProgressText = "保存の順番を待っています";
        job.PropertyChanged += OnSaveJobChanged;
        SyncSave(job);
    }

    private void DetachJob()
    {
        if (_job is not null)
        {
            _job.PropertyChanged -= OnAnalysisJobChanged;
            _job.PropertyChanged -= OnSaveJobChanged;
            _job = null;
        }
    }

    private void OnSaveJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is Job job && job == _job && e.PropertyName is nameof(Job.State) or nameof(Job.Progress))
        {
            SyncSave(job);
        }
    }

    private void SyncSave(Job job)
    {
        switch (job.State)
        {
            case JobState.Running:
                Progress = job.Progress?.Fraction ?? 0;
                ProgressText = job.Progress is { Current: int current, Total: int total }
                    ? $"{current} / {total} 試合 ・ 保存中も他の作業を続けられます"
                    : "保存中も他の作業を続けられます";
                break;
            case JobState.Completed when job.Result is SaveOutcome outcome:
                var failed = outcome.Failures.Select(f => f.TargetPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                RecordSaved(_saving.Where(i => !failed.Contains(i.TargetPath)));
                if (RecordingId is null && outcome.SavedMatchIds.Count > 0)
                {
                    RecordingId = TryGetRecordingId(outcome.SavedMatchIds[0]);
                }

                if (outcome.Failures.Count == 0)
                {
                    FinishSaved();
                }
                else
                {
                    ReturnToReview($"{outcome.SavedMatchIds.Count} 試合を保存しました。{outcome.Failures.Count} 試合は保存できませんでした（{outcome.Failures[0].Message}）。確認してもう一度保存できます。");
                }

                break;
            case JobState.Canceled:
                RecordSaved(_saving.Where(IsInLibrary));
                ReturnToReview($"保存を中止しました（保存し終えた {_saved.Count} 試合は残ります）。");
                break;
            case JobState.Failed:
                RecordSaved(_saving.Where(IsInLibrary));
                var (summary, hint, _) = job.Error is null ? ("保存できませんでした。", "", "") : FriendlyError.Describe(job.Error);
                ReturnToReview($"{summary} {hint}".Trim());
                break;
        }
    }

    private void RecordSaved(IEnumerable<SaveItem> items)
    {
        foreach (var item in items.Where(i => !_saved.Any(s => s.Segment.Index == i.Segment.Index)).ToList())
        {
            _saved.Add(item);
        }
    }

    private void FinishSaved()
    {
        ProgressText = null;
        SummaryText = ImportDisplay.SavedSummary(_saved.Count,
            _saved.Count(s => s.Info.Outcome == MatchOutcome.Win), _saved.Count(s => s.Info.Outcome == MatchOutcome.Lose));
        DiscardAnalysis();
        Review = null;
        State = ImportState.Saved;
    }

    private void ReturnToReview(string message)
    {
        ProgressText = null;
        SummaryText = message;
        State = ImportState.PendingReview;
    }

    private bool IsInLibrary(SaveItem item)
    {
        try
        {
            return _matches?.FindByClipPath(item.TargetPath) is not null;
        }
        catch (System.Data.Common.DbException ex)
        {
            AppLog.Error("Import.IsInLibrary", ex);
            return false;
        }
    }

    private long? TryGetRecordingId(long matchId)
    {
        try
        {
            return _matches?.Get(matchId)?.RecordingId;
        }
        catch (System.Data.Common.DbException ex)
        {
            AppLog.Error("Import.RecordingId", ex);
            return null;
        }
    }

    private void OnAnalysisJobChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is Job job && job == _job && e.PropertyName is nameof(Job.State) or nameof(Job.Progress))
        {
            SyncAnalysis(job);
        }
    }

    private void SyncAnalysis(Job job)
    {
        switch (job.State)
        {
            case JobState.Queued:
                State = ImportState.Waiting;
                break;
            case JobState.Running:
                State = ImportState.Analyzing;
                Progress = job.Progress?.Fraction ?? 0;
                ProgressText = job.Progress?.Remaining is TimeSpan remaining
                    ? $"{JobDisplay.RemainingText(remaining)} ・ 解析中も他の作業を続けられます"
                    : "解析中も他の作業を続けられます";
                break;
            case JobState.Completed when job.Result is AnalysisResult analysis && Analysis != analysis:
                Analysis = analysis;
                DurationSec = analysis.Recording.DurationSec;
                var matches = analysis.Matches.ToList();
                SummaryText = ImportDisplay.AnalysisSummary(matches.Count,
                    matches.Count(m => m.Info.Outcome == MatchOutcome.Win), matches.Count(m => m.Info.Outcome == MatchOutcome.Lose));
                ProgressText = null;
                State = ImportState.PendingReview;
                break;
            case JobState.Failed:
                var (summary, hint, _) = job.Error is null ? ("解析に失敗しました。", "", "") : FriendlyError.Describe(job.Error);
                SummaryText = $"{summary} {hint}".Trim();
                ProgressText = null;
                State = ImportState.Failed;
                break;
            case JobState.Canceled:
                ProgressText = null;
                State = ImportState.Canceled;
                break;
        }
    }

    /// <summary>ファイルの大きさを読む（読めなければ null）。</summary>
    internal static long? TryGetSize(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
