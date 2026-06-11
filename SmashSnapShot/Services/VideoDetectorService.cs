using System.Diagnostics;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Services;

public record BlackSegment(TimeSpan Start, TimeSpan End);

public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath)
    {
        var stderr = await RunFFmpegBlackDetectAsync(inputPath);
        var segments = ParseBlackSegments(stderr);
        return segments.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    private static async Task<string> RunFFmpegBlackDetectAsync(string inputPath)
    {
        var args = $"-i \"{inputPath}\" -vf blackdetect=d={BlackDuration}:pix_th={PixelThreshold} -an -f null -";
        var psi = new ProcessStartInfo("ffmpeg", args)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return stderr;
    }

    private static List<BlackSegment> ParseBlackSegments(string output)
    {
        var regex = new Regex(@"black_start:(?<start>[\d.]+).*?black_end:(?<end>[\d.]+)", RegexOptions.Singleline);
        var segments = new List<BlackSegment>();

        foreach (Match match in regex.Matches(output))
        {
            var start = TimeSpan.FromSeconds(double.Parse(match.Groups["start"].Value));
            var end = TimeSpan.FromSeconds(double.Parse(match.Groups["end"].Value));
            segments.Add(new BlackSegment(start, end));
        }

        return segments;
    }
}
