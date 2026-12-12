using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 自動分割の対象を選ぶ（PRC-23 の 5.。純粋ロジック）。録画のフォルダ直下の、対応する拡張子の、分割済みでない録画を、
/// 録画日時の古い順に返す。保存ルートの カット・ショート の中にあるものは除く。
/// </summary>
public static class ScheduledSplitTargets
{
    /// <summary>分割済みとみなす更新日時の差の上限（ファイルシステムの時刻の丸めを吸収する）。</summary>
    public static readonly TimeSpan ModifiedTolerance = TimeSpan.FromSeconds(1);

    /// <param name="files">録画のフォルダ直下のファイル（サブフォルダは呼び出し側で含めない）。</param>
    /// <param name="saveRoot">保存ルート（未設定なら null）。</param>
    /// <param name="splitRecords">分割の記録（ENT-13）。</param>
    /// <param name="lastWriteTime">ファイルの最終更新日時。</param>
    /// <param name="recordedAt">録画日時（並べる順）。</param>
    public static IReadOnlyList<string> Select(IEnumerable<string> files, string? saveRoot, IEnumerable<SplitRecord> splitRecords,
        Func<string, DateTime> lastWriteTime, Func<string, DateTime> recordedAt)
    {
        var split = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in splitRecords)
        {
            split[record.Path] = record.FileModifiedAt;
        }

        var excluded = string.IsNullOrWhiteSpace(saveRoot)
            ? []
            : new[] { SavePathRule.CutFolderName, SavePathRule.ShortFolderName }.Select(f => Path.Combine(saveRoot, f)).ToArray();

        return files
            .Where(VideoFileTypes.IsAllowed)
            .Where(f => !excluded.Any(folder => SavePathRule.IsInside(folder, f)))
            .Where(f => !(split.TryGetValue(f, out var at) && (lastWriteTime(f) - at).Duration() < ModifiedTolerance))
            .OrderBy(recordedAt)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>録画のフォルダが保存ルートの カット・ショート の中（同じフォルダを含む）か（設定画面で選べないようにする）。</summary>
    public static bool IsInsideOutputs(string folder, string? saveRoot)
    {
        if (string.IsNullOrWhiteSpace(saveRoot))
        {
            return false;
        }

        var probe = Path.Combine(folder, "_");
        return new[] { SavePathRule.CutFolderName, SavePathRule.ShortFolderName }
            .Any(f => SavePathRule.IsInside(Path.Combine(saveRoot, f), probe));
    }
}

/// <summary>
/// 自動分割の本体（PRC-23。<c>--scheduled-split</c> で起動したときに 1 回動かす）。前提を確かめ、対象の録画を 1 本ずつ
/// 解析して試合だけを保存し、分割の記録（ENT-13）と結果ファイル（ENT-14）を書く。settings.json は書かない。
/// ファイル・解析・保存などの外とのやり取りは差し替えられる（テストで FFmpeg を使わないため）。
/// </summary>
public sealed class ScheduledSplitRunner
{
    private readonly AppSettings _settings;
    private readonly MatchRepository? _matches;
    private readonly string? _dbProblem;

    /// <param name="settings">読み込んだ設定（読むだけ）。</param>
    /// <param name="matches">試合 DB。開けなかったときは null。</param>
    /// <param name="dbProblem">試合 DB を開けなかった理由（要約）。</param>
    public ScheduledSplitRunner(AppSettings settings, MatchRepository? matches, string? dbProblem = null)
    {
        _settings = settings;
        _matches = matches;
        _dbProblem = dbProblem;
        Analyze = DefaultAnalyzeAsync;
        Save = DefaultSaveAsync;
    }

    /// <summary>録画を解析する（既定は解析ジョブ本体。PRC-15）。</summary>
    internal Func<string, DetectionParameters, Task<AnalysisResult>> Analyze { get; set; }

    /// <summary>試合を保存する（既定は保存ジョブ本体。分割の記録はここでは書かない。PRC-05）。</summary>
    internal Func<AnalysisResult, IReadOnlyList<SaveItem>, Task<SaveOutcome>> Save { get; set; }

    internal Func<string, bool> FolderExists { get; set; } = Directory.Exists;

    internal Func<string, IEnumerable<string>> ListFiles { get; set; } =
        folder => Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly);

    internal Func<string, bool> FileExists { get; set; } = File.Exists;

    internal Func<string, DateTime> LastWriteTime { get; set; } = File.GetLastWriteTime;

    internal Func<string, DateTime> RecordedAt { get; set; } =
        path => RecordingDateResolver.Resolve(File.GetCreationTime(path), File.GetLastWriteTime(path), Path.GetFileName(path)).Value;

    /// <summary>録画ソフトが書いている途中か（他者の書き込みを拒む共有モードで開けない）。</summary>
    internal Func<string, bool> IsInUse { get; set; } = DefaultIsInUse;

    /// <summary>保存ルートに書き込めるか。</summary>
    internal Func<string, bool> CanWriteSaveRoot { get; set; } = DefaultCanWrite;

    internal Func<Task<bool>> FFmpegAvailable { get; set; } = FFmpegLocator.IsAvailableAsync;

    internal Func<string, long?> FreeSpace { get; set; } = DefaultFreeSpace;

    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>結果ファイルを書く（既定は <see cref="ScheduleStatusFile.DefaultPath"/>）。</summary>
    internal Action<ScheduleStatus> WriteStatus { get; set; } = status => ScheduleStatusFile.Write(ScheduleStatusFile.DefaultPath, status);

    /// <summary>
    /// 1 回動かす。戻り値は結果（Problem があれば前提が満たされなかった・途中で止めた）。
    /// 思いがけない例外も結果に書いて返す（窓なしで動くためダイアログは出さない）。
    /// </summary>
    public async Task<ScheduleStatus> RunAsync()
    {
        var status = new ScheduleStatus { StartedAt = Now() };
        WriteStatus(status);
        try
        {
            await RunCoreAsync(status).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Error("Schedule", ex);
            status.Problem = "思いがけないエラーで止まりました。" + FriendlyError.Describe(ex).Summary;
        }

        status.FinishedAt = Now();
        WriteStatus(status);
        AppLog.Info("Schedule", status.Problem is null
            ? $"終了: {ScheduleStatusFile.Describe(status, running: false)}"
            : $"止めました: {status.Problem}");
        return status;
    }

    private async Task RunCoreAsync(ScheduleStatus status)
    {
        var schedule = _settings.Schedule ?? new ScheduleSettings();
        var problem = await CheckAsync(schedule).ConfigureAwait(false);
        if (problem is not null || _matches is null)
        {
            status.Problem = problem ?? "試合データを開けませんでした。";
            AppLog.Warn("Schedule", $"始められません: {status.Problem}");
            return;
        }

        var saveRoot = _settings.SaveRoot!;
        var detection = _settings.ScheduleDetection;
        var targets = ScheduledSplitTargets.Select(ListFiles(schedule.SourceFolder!), saveRoot, _matches.SplitRecords(),
            LastWriteTime, RecordedAt);
        AppLog.Info("Schedule", $"開始: 対象 {targets.Count} 本（検出: {(schedule.UseManualDetection ? "手動と同じ" : "自動分割用")}）");

        foreach (var path in targets)
        {
            var (item, stop) = await SplitOneAsync(path, saveRoot, detection, _matches).ConfigureAwait(false);
            status.Items.Add(item);
            WriteStatus(status);
            AppLog.Info("Schedule", $"{item.FileName}: {item.Result}・{item.Matches} 試合・飛ばした {item.Skipped}{(item.Message is null ? "" : "・" + item.Message)}");
            if (stop is not null)
            {
                status.Problem = stop;
                return;
            }
        }
    }

    /// <summary>前提を確かめる（ERR-16）。満たしていれば null。</summary>
    private async Task<string?> CheckAsync(ScheduleSettings schedule)
    {
        if (!schedule.Enabled)
        {
            return "自動分割はオフです。";
        }

        if (string.IsNullOrWhiteSpace(schedule.SourceFolder) || !FolderExists(schedule.SourceFolder))
        {
            return "録画のフォルダが見つかりません。設定で録画のフォルダを選び直してください。";
        }

        if (string.IsNullOrWhiteSpace(_settings.SaveRoot) || !CanWriteSaveRoot(_settings.SaveRoot))
        {
            return "試合の保存先（保存ルート）に書き込めません。「設定 › 保存先と命名」を確認してください。";
        }

        if (!await FFmpegAvailable().ConfigureAwait(false))
        {
            return "FFmpeg が見つかりません。「設定 › FFmpeg・その他」の案内に従って置いてください。";
        }

        return _matches is null ? $"試合データを開けませんでした。アプリを開いて確認してください。{_dbProblem}".TrimEnd() : null;
    }

    /// <summary>録画 1 本を分割する。全体を止めるときは stop に理由を返す。</summary>
    private async Task<(ScheduleStatusItem Item, string? Stop)> SplitOneAsync(string path, string saveRoot, DetectionParameters detection,
        MatchRepository matches)
    {
        var fileName = Path.GetFileName(path);
        if (IsInUse(path))
        {
            return (new ScheduleStatusItem(fileName, ScheduleStatusItem.InUse), null);
        }

        AnalysisResult? analysis = null;
        try
        {
            analysis = await Analyze(path, detection).ConfigureAwait(false);
            var selected = analysis.Matches.Select(s => (s, s.Info)).ToList();
            var plan = SavePlanner.Create(analysis, selected, saveRoot, _settings.FileNamePattern, folderOverride: null, FileExists);
            var skipped = plan.Conflicts.Count;
            plan = SavePlanner.ApplyPolicy(plan, ConflictPolicy.Skip, analysis, _settings.FileNamePattern, FileExists);

            var saved = 0;
            IReadOnlyList<SaveFailure> failures = [];
            if (plan.Items.Count > 0)
            {
                if (plan.RequiredBytes > 0 && FreeSpace(plan.Folder) is long free && plan.RequiredBytes > free)
                {
                    const string NoSpace = "保存先の空きが足りません。空きを作ってください（残りの録画は次回に分割します）。";
                    return (new ScheduleStatusItem(fileName, ScheduleStatusItem.Failed, 0, skipped, NoSpace), NoSpace);
                }

                var outcome = await Save(analysis, plan.Items).ConfigureAwait(false);
                saved = outcome.SavedMatchIds.Count;
                failures = outcome.Failures;
            }

            if (failures.Count > 0)
            {
                var message = $"{failures.Count} 試合を保存できませんでした（{failures[0].Message}）。次回もう一度試します。";
                return (new ScheduleStatusItem(fileName, ScheduleStatusItem.Failed, saved, skipped, message), null);
            }

            matches.MarkSplit(path, analysis.Recording.FileModifiedAt ?? LastWriteTime(path), SplitSource.Scheduled, saved, Now());
            return (new ScheduleStatusItem(fileName, ScheduleStatusItem.Split, saved, skipped), null);
        }
        catch (Exception ex) when (SaveMatchesJob.IsFatal(ex))
        {
            AppLog.Error($"Schedule {fileName}", ex);
            var summary = FriendlyError.Describe(ex).Summary;
            return (new ScheduleStatusItem(fileName, ScheduleStatusItem.Failed, 0, 0, summary), summary);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Schedule {fileName}", ex);
            return (new ScheduleStatusItem(fileName, ScheduleStatusItem.Failed, 0, 0, FriendlyError.Describe(ex).Summary), null);
        }
        finally
        {
            analysis?.Cleanup();
        }
    }

    private async Task<AnalysisResult> DefaultAnalyzeAsync(string path, DetectionParameters detection)
    {
        var matches = _matches!;
        var job = new AnalyzeRecordingJob(path, detection, _settings.DefaultMyFighter,
            (before, fighter) => matches.LatestGsp(before, fighter), before => matches.LatestTotalGsp(before));
        var result = await job.RunAsync(NewContext()).ConfigureAwait(false);
        return (AnalysisResult)result!;
    }

    private async Task<SaveOutcome> DefaultSaveAsync(AnalysisResult analysis, IReadOnlyList<SaveItem> items)
    {
        var result = await new SaveMatchesJob(analysis, items, _matches!, markSplit: false).RunAsync(NewContext()).ConfigureAwait(false);
        return (SaveOutcome)result!;
    }

    private static JobContext NewContext() => new(CancellationToken.None, new Progress<JobProgress>(_ => { }));

    private static bool DefaultIsInUse(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool DefaultCanWrite(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static long? DefaultFreeSpace(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
