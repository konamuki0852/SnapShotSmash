using System.IO;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 解析ジョブ（PRC-15）。録画の切れ目を求めて区間を分類・番号付けし、サムネを作り、各試合の勝敗・キャラ・世界戦闘力を
/// 元の録画から判定する（カットはしない）。結果は <see cref="AnalysisResult"/>（確認待ち）として返す。
/// <paramref name="previousGsp"/> は指定の日時より前の、指定の自分キャラの試合で直近の世界戦闘力を、
/// <paramref name="previousTotalGsp"/> は指定の日時より前の試合で直近の総合世界戦闘力を返す（録画の中で最初に読めるまでの試合に使う）。
/// </summary>
public sealed class AnalyzeRecordingJob(string inputPath, DetectionParameters parameters, string? defaultMyFighter,
    Func<DateTime, string, long?>? previousGsp = null, Func<DateTime, long?>? previousTotalGsp = null)
{
    // 進み具合の配分（切れ目検出・サムネ・試合情報の判定）。
    private const double ScanShare = 0.3;
    private const double RefineShare = 0.1;
    private const double ThumbShare = 0.1;
    private const double JudgeStart = ScanShare + RefineShare + ThumbShare;

    private readonly VideoProcessingService _processing = new();
    private readonly WinLoseDetectorService _winLose = new();
    private readonly GspExtractionService _gsp = new();
    private readonly FighterRecognitionService _fighters = new();
    private readonly RemainingEstimator _remaining = new();

    /// <summary>解析する録画。</summary>
    public string InputPath { get; } = inputPath;

    /// <summary>ジョブキューに渡す本体。</summary>
    public async Task<object?> RunAsync(JobContext context)
    {
        try
        {
            return await AnalyzeAsync(context).ConfigureAwait(false);
        }
        catch
        {
            _processing.CleanupWorkDir();
            throw;
        }
    }

    private async Task<AnalysisResult> AnalyzeAsync(JobContext context)
    {
        var ct = context.Token;
        var file = new FileInfo(InputPath);
        var recordedAt = RecordingDateResolver.Resolve(file.CreationTime, file.LastWriteTime, file.Name);
        var name = FileNameBuilder.SanitizeRecordingName(Path.GetFileNameWithoutExtension(InputPath));

        var detectProgress = new CallbackProgress<ProcessingProgress>(p => Report(context, DetectFraction(p), DetectStage(p)));
        var scenes = await _processing.AnalyzeAsync(InputPath, name,
            parameters.SilenceEnabled, parameters.BlackEnabled, parameters.SilenceThresholdDb, parameters.SilenceHoldMs,
            parameters.BattleMinSeconds, parameters.BlackScanSeconds, parameters.BlackHoldMs, detectProgress, ct).ConfigureAwait(false);

        var classes = AnalysisRules.Classify(scenes.Select(s => (s.StartSec, s.EndSec)).ToList(), parameters.BattleMinSeconds);
        var infos = await JudgeAsync(context, scenes, classes, recordedAt.Value).ConfigureAwait(false);

        var segments = scenes
            .Select((s, i) => new AnalyzedSegment(i, s.StartSec, s.EndSec, classes[i].IsMatch, classes[i].MatchNo, s.ThumbPath, infos[i]))
            .ToList();
        var duration = scenes.Count > 0 ? scenes[^1].EndSec : (double?)null;
        var recording = new RecordingEntry(InputPath, name, recordedAt.Value, recordedAt.Source, duration, file.Length, file.LastWriteTime);
        Report(context, 1, "解析が終わりました");
        return new AnalysisResult(recording, segments, parameters, _processing);
    }

    /// <summary>試合ごとに勝敗とキャラを、試合以外の区間から世界戦闘力を判定する（判定できない項目は空）。</summary>
    private async Task<MatchInfo[]> JudgeAsync(JobContext context, IReadOnlyList<SceneInfo> scenes, IReadOnlyList<SegmentClass> classes,
        DateTime recordedAt)
    {
        var ct = context.Token;
        var infos = Enumerable.Repeat(MatchInfo.Empty, scenes.Count).ToArray();
        var lastMatch = Enumerable.Range(0, classes.Count).LastOrDefault(i => classes[i].IsMatch, -1);
        if (lastMatch < 0)
        {
            return infos;
        }

        // 判定の単位数（試合ごとに勝敗とキャラの 2、最後の試合までの試合以外の区間ごとに世界戦闘力の 1）。
        var total = Enumerable.Range(0, lastMatch + 1).Sum(i => classes[i].IsMatch ? 2 : 1);
        var done = 0;
        void Step()
        {
            done++;
            Report(context, JudgeStart + ((1 - JudgeStart) * done / total), "試合情報を判定しています", done, total);
        }

        var readings = new GspReading[lastMatch + 1];
        for (var i = 0; i <= lastMatch; i++)
        {
            ct.ThrowIfCancellationRequested();
            var scene = scenes[i];
            if (!classes[i].IsMatch)
            {
                readings[i] = new GspReading(false, await TryAsync(() => _gsp.DetectGspInRangeAsync(InputPath, scene.StartSec, scene.EndSec, ct), "Gsp").ConfigureAwait(false));
                Step();
                continue;
            }

            var outcome = await TryAsync<MatchOutcome?>(
                async () => await _winLose.DetectOutcomeInRangeAsync(InputPath, scene.StartSec, scene.EndSec, ct).ConfigureAwait(false),
                "WinLose").ConfigureAwait(false);
            Step();
            var (left, right) = await TryAsync(
                () => _fighters.RecognizeAsync(InputPath, scene.StartSec + AnalysisRules.VsCardOffsetSeconds, scene.StartSec, scene.EndSec, ct),
                "Fighter", (null, null)).ConfigureAwait(false);
            Step();

            var (my, opponent) = AnalysisRules.ResolveFighters(left, right, defaultMyFighter);
            readings[i] = new GspReading(true, MyFighter: my);
            infos[i] = new MatchInfo(
                Outcome: outcome,
                OutcomeSource: outcome is null ? null : InfoSource.Auto,
                MyFighter: my,
                OpponentFighter: opponent,
                FighterSource: my is null && opponent is null ? null : InfoSource.Auto);
        }

        // 世界戦闘力は自分キャラごとに割り当てる。録画の中で最初に読めるまでの試合は、それまでに保存した試合で直近の値を使う
        var gsps = GspTimeline.Assign(readings,
            fighter => Previous(() => previousGsp?.Invoke(recordedAt, fighter)),
            Previous(() => previousTotalGsp?.Invoke(recordedAt)));
        for (var i = 0; i <= lastMatch; i++)
        {
            if (classes[i].IsMatch && (gsps[i].Gsp is not null || gsps[i].Total is not null))
            {
                infos[i] = infos[i] with { Gsp = gsps[i].Gsp, TotalGsp = gsps[i].Total, GspSource = InfoSource.Auto };
            }
        }

        return infos;
    }

    /// <summary>録画より前の試合で直近の値。試合 DB が使えないときは null（判定は続ける）。</summary>
    private static long? Previous(Func<long?> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Analyze.PreviousGsp", ex.Message);
            return null;
        }
    }

    /// <summary>1 項目の判定。中止以外の失敗はその項目を空にして続ける（ログには残す）。</summary>
    private async Task<T?> TryAsync<T>(Func<Task<T>> judge, string label, T? fallback = default)
    {
        try
        {
            return await judge().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Analyze.{label}", $"{Path.GetFileName(InputPath)}: {ex.Message}");
            return fallback;
        }
    }

    private void Report(JobContext context, double fraction, string stage, int? current = null, int? total = null) =>
        context.Progress.Report(new JobProgress(fraction, stage, current, total, _remaining.Remaining(fraction)));

    private static double DetectFraction(ProcessingProgress p) => p.Stage switch
    {
        "scan" => ScanShare * (p.Percent ?? 0) / 100.0,
        "refine" => ScanShare + (RefineShare * (p.Percent ?? 0) / 100.0),
        "thumbnails" when p.Total is > 0 => ScanShare + RefineShare + (ThumbShare * (p.Current ?? 0) / p.Total.Value),
        _ => ScanShare + RefineShare,
    };

    private static string DetectStage(ProcessingProgress p) => p.Stage switch
    {
        "thumbnails" => "サムネを作っています",
        _ => "切れ目を探しています",
    };
}
