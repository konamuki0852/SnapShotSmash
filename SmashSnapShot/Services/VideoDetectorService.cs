using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Services;

public record BlackSegment(TimeSpan Start, TimeSpan End);

public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? progress = null)
    {
        // GPUデコードを優先し、非対応環境ではCPUデコードにフォールバック
        var (exitCode, stderr) = await RunFFmpegBlackDetectAsync(inputPath, progress, useHwAccel: true);
        if (exitCode != 0)
            (_, stderr) = await RunFFmpegBlackDetectAsync(inputPath, progress, useHwAccel: false);

        var segments = ParseBlackSegments(stderr);
        return segments.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    private static async Task<(int ExitCode, string Stderr)> RunFFmpegBlackDetectAsync(string inputPath, IProgress<int>? progress, bool useHwAccel)
    {
        var hwArg = useHwAccel ? "-hwaccel auto " : "";
        var args = $"{hwArg}-i \"{inputPath}\" -vf blackdetect=d={BlackDuration}:pix_th={PixelThreshold} -an -f null -";
        var psi = new ProcessStartInfo("ffmpeg", args)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");

        // stderr を1行ずつ読み、Duration と time= から進捗率を算出する
        var sb = new StringBuilder();
        TimeSpan? duration = null;
        var durationRegex = new Regex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        var timeRegex = new Regex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)");
        int lastPercent = -1;

        var buffer = new char[4096];
        var lineBuf = new StringBuilder();
        int read;
        while ((read = await process.StandardError.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            sb.Append(buffer, 0, read);
            lineBuf.Append(buffer, 0, read);

            var chunk = lineBuf.ToString();
            lineBuf.Clear();

            if (duration is null)
            {
                var dm = durationRegex.Match(chunk);
                if (dm.Success)
                    duration = ParseTime(dm);
            }

            if (duration is { TotalSeconds: > 0 })
            {
                Match? lastTime = null;
                foreach (Match m in timeRegex.Matches(chunk))
                    lastTime = m;

                if (lastTime is not null)
                {
                    var current = ParseTime(lastTime);
                    var percent = Math.Min(99, (int)(current.TotalSeconds / duration.Value.TotalSeconds * 100));
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(percent);
                    }
                }
            }
        }

        await process.WaitForExitAsync();
        if (process.ExitCode == 0)
            progress?.Report(100);
        return (process.ExitCode, sb.ToString());
    }

    private static TimeSpan ParseTime(Match m) =>
        TimeSpan.FromHours(int.Parse(m.Groups[1].Value))
        + TimeSpan.FromMinutes(int.Parse(m.Groups[2].Value))
        + TimeSpan.FromSeconds(double.Parse(m.Groups[3].Value));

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
