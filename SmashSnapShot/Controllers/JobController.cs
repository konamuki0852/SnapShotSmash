using System.IO.Compression;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using SmashSnapShot.Hubs;
using SmashSnapShot.Models;
using SmashSnapShot.Services;

namespace SmashSnapShot.Controllers;

[ApiController]
[Route("job")]
public class JobController : ControllerBase
{
    // この秒数以上のセグメントを「対戦」として自動選択する
    private const double BattleMinSeconds = 20;

    // アップロード上限 50GB（長時間録画を考慮しつつ無制限は避ける）
    private const long MaxUploadBytes = 50L * 1024 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".ts", ".m2ts", ".avi", ".webm" };

    // FFmpegはCPU/GPUを使い切るため、変換ジョブは常に1本ずつ実行する（DoS耐性）
    private static readonly SemaphoreSlim _processGate = new(1, 1);

    private readonly VideoDetectorService _detector;
    private readonly VideoCutterService _cutter;
    private readonly IHubContext<ProgressHub> _hub;

    // ジョブ結果をメモリに保持（シングルユーザー用途のため簡易実装）
    private static readonly Dictionary<string, JobResult> _jobs = new();

    public JobController(VideoDetectorService detector, VideoCutterService cutter, IHubContext<ProgressHub> hub)
    {
        _detector = detector;
        _cutter = cutter;
        _hub = hub;
    }

    [HttpPost("upload")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "ファイルが選択されていません。" });

        var ext = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(ext))
            return BadRequest(new { error = $"対応していないファイル形式です（対応: {string.Join(", ", AllowedExtensions)}）。" });

        var jobId = Guid.NewGuid().ToString("N");
        var tempDir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", jobId);
        Directory.CreateDirectory(tempDir);

        // 保存名はサーバー生成の固定名。元ファイル名はパスに使わない
        var tempInput = Path.Combine(tempDir, $"input{ext.ToLowerInvariant()}");

        await using (var fs = System.IO.File.Create(tempInput))
            await file.CopyToAsync(fs);

        _ = ProcessJobAsync(jobId, tempInput, SanitizeFileName(Path.GetFileNameWithoutExtension(file.FileName)));

        return Ok(new { jobId });
    }

    /// <summary>出力ファイル名に使う元ファイル名部分を無害化する</summary>
    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray())
            .TrimStart('-', '.', ' ').Trim();
        if (cleaned.Length > 60) cleaned = cleaned[..60];
        return string.IsNullOrWhiteSpace(cleaned) ? "video" : cleaned;
    }

    /// <summary>レビュー画面で選んだセグメントのみをzip化する</summary>
    [HttpPost("finalize/{jobId}")]
    public IActionResult Finalize(string jobId, [FromBody] int[] selected)
    {
        if (!_jobs.TryGetValue(jobId, out var result))
            return NotFound(new { error = "ジョブが見つかりません。" });
        if (selected.Length == 0)
            return BadRequest(new { error = "1つ以上の試合を選択してください。" });

        _ = FinalizeJobAsync(jobId, result, selected);
        return Ok();
    }

    [HttpGet("thumb/{jobId}/{index:int}")]
    public IActionResult Thumbnail(string jobId, int index)
    {
        if (!_jobs.TryGetValue(jobId, out var result) || index < 0 || index >= result.Segments.Count)
            return NotFound();

        var thumb = result.Segments[index].ThumbPath;
        if (!System.IO.File.Exists(thumb)) return NotFound();
        return PhysicalFile(thumb, "image/jpeg");
    }

    [HttpGet("download/{jobId}")]
    public IActionResult Download(string jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var result) || result.ZipPath is null || !System.IO.File.Exists(result.ZipPath))
            return NotFound(new { error = "ジョブが見つかりません。" });

        var stream = System.IO.File.OpenRead(result.ZipPath);
        return File(stream, "application/zip", $"smash_matches_{result.CreatedAt:yyyyMMdd_HHmmss}.zip");
    }

    private async Task ProcessJobAsync(string jobId, string inputPath, string baseFileName)
    {
        // 変換は常に1ジョブずつ（先行ジョブがあれば順番待ち）
        if (_processGate.CurrentCount == 0)
            await SendProgress(jobId, new { status = "detecting", message = "先行ジョブの完了を待っています...", percent = 0 });
        await _processGate.WaitAsync();
        try
        {
            // ffprobeで動画として読めるか検証（拡張子偽装・破損ファイル対策）
            var totalDuration = await _cutter.GetDurationAsync(inputPath);
            if (totalDuration <= 0)
            {
                await SendError(jobId, "動画として読み込めないファイルです。");
                return;
            }

            await SendProgress(jobId, new { status = "detecting", message = "暗転（試合の切れ目）を検出しています...", percent = 0 });

            List<TimeSpan> cutPoints;
            try
            {
                var detectProgress = new Progress<int>(async p =>
                    await SendProgress(jobId, new { status = "detecting", percent = p }));
                cutPoints = await _detector.DetectCutPointsAsync(inputPath, detectProgress);
            }
            catch (Exception ex) when (ex.Message.Contains("FFmpeg"))
            {
                await SendError(jobId, "FFmpegが見つかりません。FFmpegをインストールして環境変数PATHに追加してください。");
                return;
            }

            await SendProgress(jobId, new { status = "cutting", message = $"{cutPoints.Count + 1} 個のシーンを検出しました。カットしています...", current = 0, total = cutPoints.Count + 1 });

            var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "outputs");
            Directory.CreateDirectory(outputDir);

            var cutProgress = new Progress<(int current, int total)>(async p =>
                await SendProgress(jobId, new { status = "cutting", current = p.current, total = p.total }));

            var outputFiles = await _cutter.CutAsync(inputPath, cutPoints, outputDir, baseFileName, cutProgress);

            // サムネイルと長さを取得し、レビュー用情報を作る
            await SendProgress(jobId, new { status = "thumbnails", message = "プレビューを生成しています..." });

            var thumbDir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", $"{jobId}_thumbs");
            Directory.CreateDirectory(thumbDir);

            // サムネイル生成+埋め込みは同時3ファイルまで並列実行して短縮
            var sem = new SemaphoreSlim(3);
            var segmentTasks = outputFiles.Select(async (file, i) =>
            {
                await sem.WaitAsync();
                try
                {
                    var thumbPath = Path.Combine(thumbDir, $"{i}.jpg");
                    var duration = await _cutter.GetDurationAsync(file);
                    await _cutter.CreateThumbnailAsync(file, thumbPath);
                    await _cutter.EmbedThumbnailAsync(file, thumbPath);
                    return new SegmentInfo { FilePath = file, ThumbPath = thumbPath, DurationSec = duration };
                }
                finally { sem.Release(); }
            });

            var result = new JobResult { JobId = jobId };
            result.Segments.AddRange(await Task.WhenAll(segmentTasks));

            _jobs[jobId] = result;

            // レビュー画面へ。90秒以上を対戦と推定して事前選択
            await SendProgress(jobId, new
            {
                status = "review",
                segments = result.Segments.Select((s, i) => new
                {
                    index = i,
                    name = Path.GetFileName(s.FilePath),
                    durationSec = (int)s.DurationSec,
                    thumbUrl = $"/job/thumb/{jobId}/{i}",
                    preselected = s.DurationSec >= BattleMinSeconds
                })
            });
        }
        catch (Exception ex)
        {
            await SendError(jobId, $"処理中にエラーが発生しました: {ex.Message}");
        }
        finally
        {
            _processGate.Release();
            try { Directory.Delete(Path.GetDirectoryName(inputPath)!, true); } catch { }
        }
    }

    private async Task FinalizeJobAsync(string jobId, JobResult result, int[] selected)
    {
        try
        {
            await SendProgress(jobId, new { status = "zipping", message = "選択した試合をzipにまとめています..." });

            var zipPath = Path.Combine(Path.GetTempPath(), "SmashSnapShot", $"{jobId}.zip");
            await Task.Run(() =>
            {
                using var archive = new ZipArchive(System.IO.File.Create(zipPath), ZipArchiveMode.Create);
                foreach (var i in selected.Where(i => i >= 0 && i < result.Segments.Count))
                {
                    var f = result.Segments[i].FilePath;
                    // mp4は既に圧縮済みのため無圧縮で格納（再圧縮は時間の無駄）
                    if (System.IO.File.Exists(f))
                        archive.CreateEntryFromFile(f, Path.GetFileName(f), CompressionLevel.NoCompression);
                }
            });

            result.ZipPath = zipPath;

            await SendProgress(jobId, new
            {
                status = "done",
                total = selected.Length,
                downloadUrl = $"/job/download/{jobId}"
            });
        }
        catch (Exception ex)
        {
            await SendError(jobId, $"zip作成中にエラーが発生しました: {ex.Message}");
        }
    }

    private Task SendProgress(string jobId, object payload) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", payload);

    private Task SendError(string jobId, string message) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", new { status = "error", message });
}
