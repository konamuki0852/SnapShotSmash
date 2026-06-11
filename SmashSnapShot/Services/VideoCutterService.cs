using System.Diagnostics;

namespace SmashSnapShot.Services;

public class VideoCutterService
{
    public async Task<List<string>> CutAsync(
        string inputPath,
        List<TimeSpan> cutPoints,
        string outputDir,
        string baseFileName,
        IProgress<(int current, int total)>? progress = null)
    {
        var segments = BuildSegments(inputPath, cutPoints);
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var outputFiles = new List<string>();

        for (int i = 0; i < segments.Count; i++)
        {
            progress?.Report((i + 1, segments.Count));
            var (start, end) = segments[i];
            var matchNumber = (i + 1).ToString("D3");
            var outFile = Path.Combine(outputDir, $"{timestamp}_{baseFileName}_match_{matchNumber}.mp4");

            await RunFFmpegCutAsync(inputPath, start, end, outFile);
            outputFiles.Add(outFile);
        }

        return outputFiles;
    }

    private static List<(TimeSpan Start, TimeSpan? End)> BuildSegments(string inputPath, List<TimeSpan> cutPoints)
    {
        var segments = new List<(TimeSpan, TimeSpan?)>();
        var sorted = cutPoints.OrderBy(t => t).ToList();

        if (sorted.Count == 0)
        {
            segments.Add((TimeSpan.Zero, null));
            return segments;
        }

        segments.Add((TimeSpan.Zero, sorted[0]));
        for (int i = 0; i < sorted.Count - 1; i++)
            segments.Add((sorted[i], sorted[i + 1]));
        segments.Add((sorted[^1], null));

        return segments;
    }

    // 試合冒頭で対戦キャラが大きく映るのは各シーン開始から3秒後で固定
    private const double ThumbnailAtSeconds = 3.0;

    /// <summary>シーン開始3秒後（対戦キャラが大きく映る位置）からサムネイルJPEGを生成する</summary>
    public async Task CreateThumbnailAsync(string videoPath, string outputJpg)
    {
        var duration = await GetDurationAsync(videoPath);
        // シーンが3秒未満の場合は中間地点にフォールバック
        var at = duration > ThumbnailAtSeconds ? ThumbnailAtSeconds : duration / 2;
        var args = $"-ss {at:F1} -i \"{videoPath}\" -frames:v 1 -vf scale=640:-1 -y \"{outputJpg}\"";

        await RunFFmpegAsync(args);
    }

    /// <summary>サムネイルをmp4にカバー画像として埋め込む（エクスプローラー等のプレビュー用）</summary>
    public async Task EmbedThumbnailAsync(string videoPath, string thumbJpg)
    {
        var tempOut = videoPath + ".tmp.mp4";
        var args = $"-i \"{videoPath}\" -i \"{thumbJpg}\" -map 0 -map 1:v -c copy -disposition:v:1 attached_pic -y \"{tempOut}\"";

        var (exitCode, _) = await RunFFmpegAsync(args, throwOnError: false);

        if (exitCode == 0 && File.Exists(tempOut))
        {
            File.Delete(videoPath);
            File.Move(tempOut, videoPath);
        }
        else
        {
            // 埋め込み失敗時は元ファイルをそのまま残す
            try { File.Delete(tempOut); } catch { }
        }
    }

    public async Task<double> GetDurationAsync(string videoPath)
    {
        var args = $"-v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 \"{videoPath}\"";
        var psi = new ProcessStartInfo("ffprobe", args)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return double.TryParse(output.Trim(), out var d) ? d : 0;
    }

    /// <summary>X共有用などの範囲指定カット（再エンコードなし・無劣化）</summary>
    public async Task CutClipAsync(string inputPath, string outputPath, double startSec, double endSec)
    {
        var args = $"-i \"{inputPath}\" -ss {startSec:F3} -to {endSec:F3} -c copy -avoid_negative_ts make_zero -y \"{outputPath}\"";
        await RunFFmpegAsync(args);
    }

    private static async Task RunFFmpegCutAsync(string inputPath, TimeSpan start, TimeSpan? end, string outputPath)
    {
        var endArg = end.HasValue ? $"-to {end.Value.TotalSeconds:F3}" : string.Empty;
        var args = $"-i \"{inputPath}\" -ss {start.TotalSeconds:F3} {endArg} -c copy -avoid_negative_ts make_zero \"{outputPath}\"";
        await RunFFmpegAsync(args);
    }

    /// <summary>
    /// FFmpegを実行する。stderrは並行して読み続ける
    /// （読み取らないとパイプバッファが詰まりFFmpegがデッドロックする）。
    /// </summary>
    private static async Task<(int ExitCode, string Stderr)> RunFFmpegAsync(string args, bool throwOnError = true)
    {
        var psi = new ProcessStartInfo("ffmpeg", args)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。");
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stderr = await stderrTask;

        if (throwOnError && process.ExitCode != 0)
        {
            var tail = stderr.Length > 500 ? stderr[^500..] : stderr;
            throw new InvalidOperationException($"FFmpegエラー: {tail}");
        }

        return (process.ExitCode, stderr);
    }
}
