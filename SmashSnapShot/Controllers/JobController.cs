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
    [DisableRequestSizeLimit]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { error = "ファイルが選択されていません。" });

        var jobId = Guid.NewGuid().ToString("N");
        var tempDir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", jobId);
        Directory.CreateDirectory(tempDir);

        var ext = Path.GetExtension(file.FileName);
        var tempInput = Path.Combine(tempDir, $"input{ext}");

        await using (var fs = System.IO.File.Create(tempInput))
            await file.CopyToAsync(fs);

        // バックグラウンドで処理実行
        _ = ProcessJobAsync(jobId, tempInput, Path.GetFileNameWithoutExtension(file.FileName));

        return Ok(new { jobId });
    }

    [HttpGet("download/{jobId}")]
    public IActionResult Download(string jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var result))
            return NotFound(new { error = "ジョブが見つかりません。" });

        var zipPath = Path.Combine(Path.GetTempPath(), "SmashSnapShot", $"{jobId}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);

        using (var archive = new ZipArchive(System.IO.File.Create(zipPath), ZipArchiveMode.Create))
        {
            foreach (var file in result.OutputFiles.Where(System.IO.File.Exists))
            {
                archive.CreateEntryFromFile(file, Path.GetFileName(file));
            }
        }

        var stream = System.IO.File.OpenRead(zipPath);
        return File(stream, "application/zip", $"smash_matches_{result.CreatedAt:yyyyMMdd_HHmmss}.zip");
    }

    private async Task ProcessJobAsync(string jobId, string inputPath, string baseFileName)
    {
        try
        {
            await SendProgress(jobId, "detecting", "暗転を検出しています...");

            List<TimeSpan> cutPoints;
            try
            {
                cutPoints = await _detector.DetectCutPointsAsync(inputPath);
            }
            catch (Exception ex) when (ex.Message.Contains("FFmpeg"))
            {
                await SendError(jobId, "FFmpegが見つかりません。FFmpegをインストールして環境変数PATHに追加してください。");
                return;
            }

            if (cutPoints.Count == 0)
            {
                await SendError(jobId, "暗転が検出されませんでした。動画全体を1試合として保存します。");
                cutPoints = new List<TimeSpan>();
            }

            await SendProgress(jobId, "cutting", $"{cutPoints.Count + 1} 試合を検出しました。カット処理を開始します...");

            var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "outputs");
            Directory.CreateDirectory(outputDir);

            var progress = new Progress<(int current, int total)>(async p =>
            {
                await SendCuttingProgress(jobId, p.current, p.total);
            });

            var outputFiles = await _cutter.CutAsync(inputPath, cutPoints, outputDir, baseFileName, progress);

            _jobs[jobId] = new JobResult { JobId = jobId, OutputFiles = outputFiles };

            await _hub.Clients.Group(jobId).SendAsync("Progress", new
            {
                status = "done",
                total = outputFiles.Count,
                downloadUrl = $"/job/download/{jobId}"
            });
        }
        catch (Exception ex)
        {
            await SendError(jobId, $"処理中にエラーが発生しました: {ex.Message}");
        }
        finally
        {
            // 入力一時ファイルを削除
            try { Directory.Delete(Path.GetDirectoryName(inputPath)!, true); } catch { }
        }
    }

    private Task SendProgress(string jobId, string status, string message) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", new { status, message });

    private Task SendCuttingProgress(string jobId, int current, int total) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", new { status = "cutting", current, total });

    private Task SendError(string jobId, string message) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", new { status = "error", message });
}
