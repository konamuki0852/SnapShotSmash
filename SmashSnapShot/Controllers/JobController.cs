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
        if (!_jobs.TryGetValue(jobId, out var result) || result.ZipPath is null || !System.IO.File.Exists(result.ZipPath))
            return NotFound(new { error = "ジョブが見つかりません。" });

        var stream = System.IO.File.OpenRead(result.ZipPath);
        return File(stream, "application/zip", $"smash_matches_{result.CreatedAt:yyyyMMdd_HHmmss}.zip");
    }

    private async Task ProcessJobAsync(string jobId, string inputPath, string baseFileName)
    {
        try
        {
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

            await SendProgress(jobId, new { status = "cutting", message = $"{cutPoints.Count + 1} 試合を検出しました。カットしています...", current = 0, total = cutPoints.Count + 1 });

            var outputDir = Path.Combine(Directory.GetCurrentDirectory(), "outputs");
            Directory.CreateDirectory(outputDir);

            var cutProgress = new Progress<(int current, int total)>(async p =>
                await SendProgress(jobId, new { status = "cutting", current = p.current, total = p.total }));

            var outputFiles = await _cutter.CutAsync(inputPath, cutPoints, outputDir, baseFileName, cutProgress);

            // zipを事前作成しておき、ダウンロードボタンを押したら即返せるようにする
            await SendProgress(jobId, new { status = "zipping", message = "ダウンロード用zipを作成しています..." });

            var zipPath = Path.Combine(Path.GetTempPath(), "SmashSnapShot", $"{jobId}.zip");
            await Task.Run(() =>
            {
                using var archive = new ZipArchive(System.IO.File.Create(zipPath), ZipArchiveMode.Create);
                foreach (var f in outputFiles.Where(System.IO.File.Exists))
                    archive.CreateEntryFromFile(f, Path.GetFileName(f));
            });

            _jobs[jobId] = new JobResult { JobId = jobId, OutputFiles = outputFiles, ZipPath = zipPath };

            await SendProgress(jobId, new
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

    private Task SendProgress(string jobId, object payload) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", payload);

    private Task SendError(string jobId, string message) =>
        _hub.Clients.Group(jobId).SendAsync("Progress", new { status = "error", message });
}
