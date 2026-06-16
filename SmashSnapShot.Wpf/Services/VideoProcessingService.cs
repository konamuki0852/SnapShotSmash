using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>処理パイプラインの進捗通知</summary>
public record ProcessingProgress(string Stage, int? Percent, int? Current, int? Total, string? Message);

/// <summary>
/// 検出→カット→サムネイル生成のパイプライン全体を実行するオーケストレータ。
/// 旧Webアプリ版の JobController.ProcessJobAsync に相当する。
/// </summary>
public class VideoProcessingService
{
    private readonly VideoDetectorService _detector = new();
    private readonly VideoCutterService _cutter = new();

    // 複数ファイルを順次処理するため、作業ディレクトリを蓄積する
    private readonly List<string> _workDirs = new();

    public async Task<List<SceneInfo>> ProcessAsync(
        string inputPath,
        string baseFileName,
        IProgress<ProcessingProgress> progress,
        CancellationToken ct = default)
    {
        // ffprobeで動画として読めるか検証（拡張子偽装・破損ファイル対策）
        var totalDuration = await _cutter.GetDurationAsync(inputPath, ct);
        if (totalDuration <= 0)
            throw new InvalidOperationException("動画として読み込めないファイルです。");

        progress.Report(new("detecting", 0, null, null, "暗転（試合の切れ目）を検出しています..."));
        var detectProgress = new Progress<int>(p =>
            progress.Report(new("detecting", p, null, null, null)));
        var cutPoints = await _detector.DetectCutPointsAsync(inputPath, detectProgress, ct);

        var total = cutPoints.Count + 1;
        progress.Report(new("cutting", null, 0, total, $"{total} 個のシーンを検出しました。カットしています..."));

        var workDir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        _workDirs.Add(workDir);

        var cutProgress = new Progress<(int current, int total)>(p =>
            progress.Report(new("cutting", null, p.current, p.total, null)));
        var files = await _cutter.CutAsync(inputPath, cutPoints, workDir, baseFileName, cutProgress, ct);

        progress.Report(new("thumbnails", null, 0, files.Count, "プレビューを生成しています..."));

        var thumbDir = Path.Combine(workDir, "thumbs");
        Directory.CreateDirectory(thumbDir);

        // サムネイル生成+埋め込みは同時3ファイルまで並列実行して短縮
        var sem = new SemaphoreSlim(3);
        int done = 0;
        var tasks = files.Select(async (file, i) =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var thumbPath = Path.Combine(thumbDir, $"{i}.jpg");
                var duration = await _cutter.GetDurationAsync(file, ct);
                // 極端に短い/キーフレームの無いシーンはフレームを持たずサムネ生成に失敗しうる。
                // その場合でも処理全体は止めず、そのシーンはサムネ無しで残す（キャンセルは中断）。
                try
                {
                    await _cutter.CreateThumbnailAsync(file, thumbPath, ct);
                    await _cutter.EmbedThumbnailAsync(file, thumbPath, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch { /* このシーンのサムネはスキップ */ }
                var thumb = File.Exists(thumbPath) ? thumbPath : "";
                var current = Interlocked.Increment(ref done);
                progress.Report(new("thumbnails", null, current, files.Count, null));
                return new SceneInfo(file, thumb, duration, baseFileName);
            }
            finally { sem.Release(); }
        });

        var scenes = await Task.WhenAll(tasks);
        return scenes.OrderBy(s => s.FilePath).ToList();
    }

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
