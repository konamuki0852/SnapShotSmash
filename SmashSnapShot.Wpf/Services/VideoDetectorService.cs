using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Services;

/// <summary>検出された暗転区間（開始・終了）。試合の切れ目の候補になる。</summary>
public record BlackSegment(TimeSpan Start, TimeSpan End);

/// <summary>
/// FFmpeg の blackdetect で暗転区間を検出する。スマブラの試合間にある暗転を手がかりに、
/// 連続録画から試合のカット点を求める（進捗％つき・タイムアウト＋プロセスツリーKill付き）。
/// </summary>
public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    // 長時間録画でも検出が終わらない場合の保険
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromHours(4);

    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        // GPUデコードを優先し、非対応環境ではCPUデコードにフォールバック
        var (exitCode, stderr) = await RunFFmpegBlackDetectAsync(inputPath, progress, useHwAccel: true, ct);
        if (exitCode != 0)
            (_, stderr) = await RunFFmpegBlackDetectAsync(inputPath, progress, useHwAccel: false, ct);

        var segments = ParseBlackSegments(stderr);
        return segments.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    private static async Task<(int ExitCode, string Stderr)> RunFFmpegBlackDetectAsync(string inputPath, IProgress<int>? progress, bool useHwAccel, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        if (useHwAccel)
        {
            psi.ArgumentList.Add("-hwaccel");
            psi.ArgumentList.Add("auto");
        }
        // ローカルファイル以外（http/hls等）をファイル内部から参照させない（SSRF対策）
        psi.ArgumentList.Add("-protocol_whitelist");
        psi.ArgumentList.Add("file,pipe");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"blackdetect=d={BlackDuration}:pix_th={PixelThreshold}");
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // stderr を1行ずつ読み、Duration と time= から進捗率を算出する
        var sb = new StringBuilder();
        TimeSpan? duration = null;
        var durationRegex = new Regex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        var timeRegex = new Regex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)");
        int lastPercent = -1;

        var buffer = new char[4096];
        var lineBuf = new StringBuilder();
        int read;
        while ((read = await ReadWithTimeoutAsync(process, buffer, linked.Token, ct)) > 0)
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

    /// <summary>stderr読み取りにタイムアウト/キャンセルを適用。超過時はプロセスツリーごとKillする</summary>
    private static async Task<int> ReadWithTimeoutAsync(Process process, char[] buffer, CancellationToken token, CancellationToken userCt)
    {
        try
        {
            return await process.StandardError.ReadAsync(buffer.AsMemory(), token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (userCt.IsCancellationRequested) throw new OperationCanceledException(userCt);
            throw new InvalidOperationException("暗転検出がタイムアウトしました。");
        }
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
