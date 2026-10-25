using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>処理パイプラインの進捗通知</summary>
public record ProcessingProgress(string Stage, int? Percent, int? Current, int? Total, string? Message);

/// <summary>
/// 保存時にカットする1区間のジョブ（入力・出力名・区間・世界戦闘力・勝敗）。
/// <c>Gsp</c> は出力名に付ける世界戦闘力（分割時に非試合シーンから検出・流用。未検出は null）。
/// <c>WinLose</c> は勝敗トークン（win/lose/unknown。未判定は null。勝ち/負けは出力名に `_W`/`_L` を付与）。
/// </summary>
public record CutJob(string InputPath, string BaseName, int MatchNumber, double StartSec, double EndSec, long? Gsp = null, string? WinLose = null);

/// <summary>保存された1クリップ（出力パス・サムネイル・勝敗トークン）。</summary>
public record SavedClip(string FilePath, string ThumbPath, string? WinLose = null);

/// <summary>
/// 保存（カット）フェーズの進捗。今どのクリップで何をしているか（<paramref name="Step"/>・
/// <paramref name="CurrentName"/>）と、次に何を処理するか（<paramref name="NextName"/>）を伝える。
/// </summary>
public record CutProgress(int Current, int Total, string CurrentName, string Step, string? NextName);

/// <summary>
/// 分割パイプラインのオーケストレータ。**新フロー**:
///   解析（暗転検出＋各区間のサムネイル生成・カットはしない） → ユーザー選択
///   → 選択区間の統合 → 保存時にその区間だけをカット。
/// これにより、非対戦区間を含む全区間を毎回カットせず、選択分のみカットするため処理が軽くなる。
/// </summary>
public class VideoProcessingService
{
    private readonly VideoDetectorService _detector = new();
    private readonly VideoCutterService _cutter = new();

    // 作業ディレクトリ（サムネイル等）を蓄積し、まとめて掃除する
    private readonly List<string> _workDirs = new();

    /// <summary>
    /// 暗転を検出して区間に分割し、各区間のレビュー用サムネイルを生成する（**カットはしない**）。
    /// </summary>
    public async Task<List<SceneInfo>> AnalyzeAsync(
        string inputPath,
        string baseFileName,
        bool useSilence,
        bool useBlack,
        int silenceNoiseDb,
        int silenceHoldMs,
        int battleMinSeconds,
        int blackScanSeconds,
        int blackHoldMs,
        IProgress<ProcessingProgress> progress,
        CancellationToken ct = default)
    {
        // ffprobeで動画として読めるか検証（拡張子偽装・破損ファイル対策）
        var totalDuration = await _cutter.GetDurationAsync(inputPath, ct);
        if (totalDuration <= 0)
            throw new InvalidOperationException("動画として読み込めないファイルです。");

        // 暗転とみなす最小継続（ミリ秒→秒）。blackdetect の d= に渡す（blackdetect 側でフレーム量子化される）。
        var blackMinSec = blackHoldMs / 1000.0;

        progress.Report(new("scan", 0, null, null, "動画を走査しています..."));
        var scanProgress = new Progress<int>(p => progress.Report(new("scan", p, null, null, null)));
        var allCuts = new List<double>();

        if (useSilence)
        {
            // ① 無音検出（scan ステージ）。無音継続下限は fps でフレーム境界へ切り上げて秒換算する。
            var fps = await _cutter.GetFpsAsync(inputPath, ct);
            var minSilenceHoldSec = SilenceDetection.MsToFrameAlignedSeconds(silenceHoldMs, fps);
            var silenceCuts = (await _detector.DetectCutPointsAsync(inputPath, silenceNoiseDb, minSilenceHoldSec, scanProgress, ct))
                .Select(t => t.TotalSeconds).ToList();
            allCuts.AddRange(silenceCuts);

            // ② 【合わせ技】暗転も有効なら、無音で特定した試合シーン（一定長超）の冒頭 N 秒を暗転で全数走査して補う（refine ステージ）。
            //    無音がほぼ無い短い暗転（待機→対戦の直前など）を拾うのが狙い。
            if (useBlack)
            {
                progress.Report(new("refine", 0, null, null, "試合冒頭の暗転を確認しています..."));
                var battles = BuildSegments(silenceCuts, totalDuration).Where(s => s.End - s.Start > battleMinSeconds).ToList();
                for (int i = 0; i < battles.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var b = battles[i];
                    var window = Math.Min(blackScanSeconds, b.End - b.Start);
                    var blackCuts = await _detector.DetectBlackCutsInWindowAsync(inputPath, b.Start, window, blackMinSec, ct: ct);
                    allCuts.AddRange(blackCuts.Select(t => t.TotalSeconds));
                    progress.Report(new("refine", (i + 1) * 100 / battles.Count, null, null, null));
                }
            }
        }
        else
        {
            // 暗転のみ有効: 試合シーンを無音で特定できないため、全尺を暗転で全数走査する（scan ステージ）。
            var blackCuts = await _detector.DetectBlackCutsInWindowAsync(inputPath, 0, totalDuration, blackMinSec, scanProgress, ct);
            allCuts.AddRange(blackCuts.Select(t => t.TotalSeconds));
        }
        progress.Report(new("refine", 100, null, null, null));

        // ③ 検出した切れ目で区間を再構築する
        var segments = BuildSegments(allCuts, totalDuration);

        var workDir = AppPaths.NewWorkDir();
        Directory.CreateDirectory(workDir);
        _workDirs.Add(workDir);
        var thumbDir = Path.Combine(workDir, "thumbs");
        Directory.CreateDirectory(thumbDir);

        // サムネイルは同時3つまで並列生成（元動画から直接フレーム抽出。カットはしない）
        var sem = new SemaphoreSlim(3);
        int done = 0;
        // 進捗はリアルタイムでなく、開始/1秒ごと/完了の3回だけ通知（タスク側は done を増やすだけ）
        using var ticker = new ProgressTicker(
            onStart: () => progress.Report(new("thumbnails", null, 0, segments.Count,
                $"{segments.Count} 個のシーンを検出しました。プレビューを生成しています...")),
            onTick: () => progress.Report(new("thumbnails", null, done, segments.Count, null)),
            onComplete: () => progress.Report(new("thumbnails", null, segments.Count, segments.Count, null)));

        var tasks = segments.Select(async (seg, i) =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var dur = seg.End - seg.Start;
                var at = seg.Start + (dur > 3.0 ? 3.0 : dur / 2); // 試合冒頭でキャラが映る3秒地点
                var thumbPath = Path.Combine(thumbDir, $"{i}.jpg");
                try { await _cutter.ExtractFrameAsync(inputPath, at, thumbPath, 640, ct); }
                catch (OperationCanceledException) { throw; }
                catch { /* このシーンのサムネはスキップ */ }
                var thumb = File.Exists(thumbPath) ? thumbPath : "";
                Interlocked.Increment(ref done); // 値の更新のみ（通知はTimer）
                return (i, new SceneInfo(baseFileName, inputPath, seg.Start, seg.End, thumb));
            }
            finally { sem.Release(); }
        });

        var scenes = await Task.WhenAll(tasks);
        return scenes.OrderBy(s => s.i).Select(s => s.Item2).ToList();
    }

    /// <summary>カット点（秒）から区間 [start,end] 列を作る（先頭 0〜末尾 totalDuration。極短な区間は捨てる）。</summary>
    private static List<(double Start, double End)> BuildSegments(IEnumerable<double> cutSeconds, double totalDuration)
    {
        var bounds = new List<double> { 0 };
        bounds.AddRange(cutSeconds);
        bounds.Add(totalDuration);
        bounds = bounds.Distinct().OrderBy(t => t).ToList();

        var segments = new List<(double Start, double End)>();
        for (int i = 0; i < bounds.Count - 1; i++)
            if (bounds[i + 1] - bounds[i] > 0.05)
                segments.Add((bounds[i], bounds[i + 1]));
        return segments;
    }

    /// <summary>
    /// 選択・統合済みの区間（<paramref name="jobs"/>）を保存先へカットする（無劣化 -c copy）。
    /// 各クリップにはサムネイルを生成して埋め込む（エクスプローラーのプレビュー用）。
    /// </summary>
    public async Task<List<SavedClip>> CutRangesAsync(
        IReadOnlyList<CutJob> jobs,
        string destDir,
        IProgress<CutProgress>? progress = null,
        CancellationToken ct = default)
    {
        var thumbDir = AppPaths.NewWorkDir();
        Directory.CreateDirectory(thumbDir);
        _workDirs.Add(thumbDir);

        var saved = new List<SavedClip>();

        // 出力ファイル名: {元ファイル名}_{インデックス番号}[_{世界戦闘力}][_{W|L}].mp4
        // 世界戦闘力が未検出なら _{gsp} を付けない。勝敗は末尾（GSP の後）に勝ち=_W／負け=_L（判定不可は付けない）。
        static string WinLoseSuffix(string? token) =>
            WinLoseParsing.FromToken(token) is MatchOutcome o ? WinLoseParsing.FileSuffix(o) : "";
        static string FileName(CutJob j) =>
            $"{j.BaseName}_{j.MatchNumber:D3}{(j.Gsp is long g ? $"_{g}" : "")}{WinLoseSuffix(j.WinLose)}.mp4";
        static string Name(CutJob j) => $"{j.BaseName} #{j.MatchNumber}（{Fmt(j.StartSec)}〜{Fmt(j.EndSec)}）";

        for (int i = 0; i < jobs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var job = jobs[i];
            var next = i + 1 < jobs.Count ? Name(jobs[i + 1]) : null;
            var outFile = Path.Combine(destDir, FileName(job));

            progress?.Report(new CutProgress(i + 1, jobs.Count, Name(job), "カット中", next));
            await _cutter.CutClipAsync(job.InputPath, outFile, job.StartSec, job.EndSec);

            // サムネイル生成＋mp4へ埋め込み（失敗しても保存自体は成功扱い）
            var thumb = "";
            try
            {
                progress?.Report(new CutProgress(i + 1, jobs.Count, Name(job), "サムネイル生成中", next));
                var thumbPath = Path.Combine(thumbDir, $"saved_{i}.jpg");
                await _cutter.CreateThumbnailAsync(outFile, thumbPath, ct);
                await _cutter.EmbedThumbnailAsync(outFile, thumbPath, ct);
                if (File.Exists(thumbPath)) thumb = thumbPath;
            }
            catch (OperationCanceledException) { throw; }
            catch { /* サムネはスキップ */ }

            saved.Add(new SavedClip(outFile, thumb, job.WinLose));
        }
        return saved;
    }

    // 秒を m:ss 表記に（進捗表示用）
    private static string Fmt(double sec) => $"{(int)sec / 60}:{(int)sec % 60:00}";

    /// <summary>全作業ディレクトリを削除する（保存完了後・やり直し時）</summary>
    public void CleanupWorkDir()
    {
        foreach (var dir in _workDirs)
        {
            try { Directory.Delete(dir, true); } catch { }
        }
        _workDirs.Clear();
    }
}
