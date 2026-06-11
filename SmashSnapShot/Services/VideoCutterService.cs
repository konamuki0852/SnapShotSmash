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

    private static async Task RunFFmpegCutAsync(string inputPath, TimeSpan start, TimeSpan? end, string outputPath)
    {
        var endArg = end.HasValue ? $"-to {end.Value.TotalSeconds:F3}" : string.Empty;
        var args = $"-i \"{inputPath}\" -ss {start.TotalSeconds:F3} {endArg} -c copy -avoid_negative_ts make_zero \"{outputPath}\"";

        var psi = new ProcessStartInfo("ffmpeg", args)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。");
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            var err = await process.StandardError.ReadToEndAsync();
            throw new InvalidOperationException($"FFmpegエラー: {err}");
        }
    }
}
