using Microsoft.AspNetCore.Mvc;
using SmashSnapShot.Services;

namespace SmashSnapShot.Controllers;

public class ClipFileInfo
{
    public string Name { get; set; } = string.Empty;
    public double SizeMB { get; set; }
}

public class CutRequest
{
    public string File { get; set; } = string.Empty;
    public double Start { get; set; }
    public double End { get; set; }
}

/// <summary>保存済み試合動画のX共有用カット編集</summary>
public class ClipController : Controller
{
    private readonly VideoCutterService _cutter;

    public ClipController(VideoCutterService cutter) => _cutter = cutter;

    private static string OutputsDir => Path.Combine(Directory.GetCurrentDirectory(), "outputs");
    private static string ClipsDir => Path.Combine(OutputsDir, "clips");

    /// <summary>パストラバーサル対策: ファイル名のみ受け付け、最終パスが指定ディレクトリ配下かも確認する</summary>
    private static string? Resolve(string dir, string file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        var name = Path.GetFileName(file);
        if (!name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return null;

        var path = Path.GetFullPath(Path.Combine(dir, name));
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;

        return System.IO.File.Exists(path) ? path : null;
    }

    // 保存済み動画の一覧
    public IActionResult Index()
    {
        var files = Directory.Exists(OutputsDir)
            ? Directory.GetFiles(OutputsDir, "*.mp4")
                .OrderByDescending(System.IO.File.GetLastWriteTime)
                .Select(f => new ClipFileInfo
                {
                    Name = Path.GetFileName(f),
                    SizeMB = new FileInfo(f).Length / 1048576.0
                })
                .ToList()
            : new List<ClipFileInfo>();

        return View(files);
    }

    // 動画ごとのカット編集ページ
    public IActionResult Edit(string file)
    {
        if (Resolve(OutputsDir, file) is null) return NotFound();
        ViewBag.FileName = Path.GetFileName(file);
        return View();
    }

    // 動画ストリーミング（シーク対応）
    public IActionResult Video(string file)
    {
        var path = Resolve(OutputsDir, file);
        if (path is null) return NotFound();
        return PhysicalFile(path, "video/mp4", enableRangeProcessing: true);
    }

    // 範囲カット実行
    [HttpPost]
    public async Task<IActionResult> Cut([FromBody] CutRequest req)
    {
        var inputPath = Resolve(OutputsDir, req.File);
        if (inputPath is null) return NotFound(new { error = "動画が見つかりません。" });
        if (!double.IsFinite(req.Start) || !double.IsFinite(req.End) || req.Start < 0 || req.End > 86400)
            return BadRequest(new { error = "開始・終了位置が不正です。" });
        if (req.End <= req.Start) return BadRequest(new { error = "終了位置は開始位置より後にしてください。" });

        Directory.CreateDirectory(ClipsDir);
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var clipName = $"{baseName}_clip_{(int)req.Start}s-{(int)req.End}s.mp4";
        var outputPath = Path.Combine(ClipsDir, clipName);

        await _cutter.CutClipAsync(inputPath, outputPath, req.Start, req.End);

        var sizeMB = new FileInfo(outputPath).Length / 1048576.0;
        var duration = await _cutter.GetDurationAsync(outputPath);

        return Ok(new
        {
            downloadUrl = $"/clip/download?file={Uri.EscapeDataString(clipName)}",
            sizeMB = Math.Round(sizeMB, 1),
            durationSec = Math.Round(duration, 1)
        });
    }

    // カット済みクリップのダウンロード
    public IActionResult Download(string file)
    {
        var path = Resolve(ClipsDir, file);
        if (path is null) return NotFound();
        return PhysicalFile(path, "video/mp4", Path.GetFileName(path));
    }
}
