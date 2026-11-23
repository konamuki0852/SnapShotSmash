using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using Xunit.Abstractions;

namespace SmashSnapShot.Tests;

/// <summary>
/// 録画設定の互換性（TC-24b・TC-24c。NFR-12）。環境変数 <c>SMASHSNAPSHOT_COMPAT_DIR</c> のフォルダにある、同じ録画をよくある設定で作り直した
/// 変種（作り方は private の docs/調査/録画設定の互換性）を解析し、名前が <c>00_base</c> で始まる基準の録画と同じ結果になることを確かめる。
/// 実データの値はテストコードに書かない（基準との比較だけ）。
/// </summary>
public sealed class RecordingCompatibilityTests(ITestOutputHelper output)
{
    private const double Tolerance = 0.3;

    [CompatDirFact]
    public async Task Every_variant_gives_the_same_matches_as_the_base_recording()
    {
        var files = Directory.GetFiles(CompatDirFactAttribute.Dir).Where(VideoFileTypes.IsAllowed).Order(StringComparer.Ordinal).ToList();
        var basePath = files.Single(f => Path.GetFileName(f).StartsWith("00_base", StringComparison.Ordinal));
        var expected = await AnalyzeAsync(basePath);
        Assert.NotEmpty(expected.Matches);

        var failures = new List<string>();
        foreach (var file in files.Where(f => f != basePath))
        {
            var actual = await AnalyzeAsync(file);
            var name = Path.GetFileNameWithoutExtension(file);
            output.WriteLine($"{name}: {actual.Plan} 余り {actual.ClipLead:F2}s");
            if (actual.Matches.Count != expected.Matches.Count)
            {
                failures.Add($"{name}: 試合数 {actual.Matches.Count}（基準 {expected.Matches.Count}）");
                continue;
            }

            // 名前に _extra_ を含む変種は確認範囲の外（雑音 -50dBFS・音声なし等）。試合の数・始まり・試合情報だけを求め、終わりのずれは許す
            // （音声なしは暗転の中ほどで切るので、試合の終わりが無音で切るより後ろになる）
            var extra = name.Contains("_extra_", StringComparison.Ordinal);
            foreach (var (e, a) in expected.Matches.Zip(actual.Matches))
            {
                if (Math.Abs(e.StartSec - a.StartSec) > Tolerance || (!extra && Math.Abs(e.EndSec - a.EndSec) > Tolerance))
                {
                    failures.Add($"{name}: #{e.MatchNo} の境界 {a.StartSec:F2}〜{a.EndSec:F2}（基準 {e.StartSec:F2}〜{e.EndSec:F2}）");
                }

                if (a.Info != e.Info)
                {
                    failures.Add($"{name}: #{e.MatchNo} の試合情報 {a.Info}（基準 {e.Info}）");
                }
            }

            if (actual.ClipFighters != expected.ClipFighters)
            {
                failures.Add($"{name}: 試合ファイルから読んだキャラ {actual.ClipFighters}（基準 {expected.ClipFighters}）");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private sealed record Outcome(IReadOnlyList<AnalyzedSegment> Matches, string Plan, double ClipLead, (string?, string?) ClipFighters);

    /// <summary>解析し、2 試合目（無ければ 1 試合目）を保存と同じ方法で切り出して、試合ファイルからキャラを読み直す。</summary>
    private static async Task<Outcome> AnalyzeAsync(string path)
    {
        using var queue = new JobQueue();
        var job = new AnalyzeRecordingJob(path, DetectionProfiles.Defaults, defaultMyFighter: null);
        var queued = queue.Enqueue(JobKind.Analyze, "解析", Path.GetFileName(path), [path], job.RunAsync);
        await queued.Completion.WaitAsync(TimeSpan.FromMinutes(60));
        var result = Assert.IsType<AnalysisResult>(queued.Result);
        try
        {
            var matches = result.Matches.ToList();
            var cutter = new VideoCutterService();
            var plan = await new VideoDetectorService().PlanCutsAsync(path, result.AudioTrackCount, DetectionProfiles.StandardSilenceThresholdDb,
                await cutter.GetDurationAsync(path));
            var target = matches.Skip(1).FirstOrDefault() ?? matches.FirstOrDefault();
            if (target is null)
            {
                return new Outcome(matches, plan.Reason, 0, (null, null));
            }

            var clip = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", $"compat_{Guid.NewGuid():N}.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(clip)!);
            try
            {
                await cutter.CutClipAsync(path, clip, target.StartSec, target.EndSec, default, result.GameAudioTrack, result.AudioTrackCount);
                var duration = await cutter.GetDurationAsync(clip);
                var lead = AnalysisRules.ClipLeadSeconds(duration, target.StartSec, target.EndSec);
                var fighters = await new FighterRecognitionService().RecognizeAsync(clip, AnalysisRules.VsCardOffsetSeconds + lead, 0, duration);
                return new Outcome(matches, $"{(plan.UseBlack ? "暗転" : "無音")} {plan.Reason}", lead, fighters);
            }
            finally
            {
                File.Delete(clip);
            }
        }
        finally
        {
            result.Cleanup();
        }
    }
}

/// <summary>録画設定の変種のフォルダが環境変数で渡されたときだけ実行する。</summary>
public sealed class CompatDirFactAttribute : FactAttribute
{
    public const string VariableName = "SMASHSNAPSHOT_COMPAT_DIR";

    public CompatDirFactAttribute()
    {
        var dir = Environment.GetEnvironmentVariable(VariableName);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            Skip = $"{VariableName} に録画設定の変種のフォルダを設定したときだけ実行する結合テスト";
        }
    }

    /// <summary>設定されたフォルダ。</summary>
    public static string Dir => Environment.GetEnvironmentVariable(VariableName)!;
}
