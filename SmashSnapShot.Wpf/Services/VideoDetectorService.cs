using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Services;

/// <summary>検出された暗転区間（開始・終了）。試合の切れ目の候補になる。</summary>
public record BlackSegment(TimeSpan Start, TimeSpan End);

/// <summary>
/// FFmpeg で暗転区間を検出する。スマブラの試合間にある暗転を手がかりに、連続録画から試合のカット点を求める
/// （進捗％つき・タイムアウト＋プロセスツリー Kill 付き）。
///
/// <b>全フレームを復号して blackdetect にかける確実な方式</b>。GPU デコード（可能なら縮小）→ GPU デコード（自動）
/// → CPU の順にフォールバックする。速度より確実性を優先している。
///
/// ※以前あった「ffprobe のパケットサイズ走査による高速な粗検出＋候補周辺だけの局所精密検出（中央クロップ）」は、
///   CBR エンコード等で暗転を取りこぼし、試合と非試合が 1 本に結合する不具合があったため廃止し、フル検出に一本化した。
/// </summary>
public partial class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    // GPU 縮小時の検出用サイズ（暗転判定は平均輝度だけ見れば足りるので小さくしてよい）。
    private const int DetectWidth = 128;
    private const int DetectHeight = 72;

    // 長時間録画でも検出が終わらない場合の保険
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromHours(4);

    // フル検出時のデコード経路。
    private enum DecodeMode
    {
        CudaDownscale, // NVIDIA: GPUでデコード＆縮小し、小さいフレームだけCPUへ転送
        HwAuto,        // GPUデコード（自動選択）
        Cpu            // CPUデコード
    }

    /// <summary>1回の blackdetect 実行設定。</summary>
    private record DetectPass(DecodeMode Mode, double BlackDuration);

    /// <summary>
    /// カット点（暗転の中点）を求める。<paramref name="scanProgress"/> に処理進捗（0-100＝映像の処理時刻/総尺）を通知する。
    /// <paramref name="refineProgress"/> は UI 互換のため残し、完了時に 100 を通知する（局所精密検出は廃止）。
    /// </summary>
    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? scanProgress = null, IProgress<int>? refineProgress = null, CancellationToken ct = default)
    {
        var cuts = await DetectFullAsync(inputPath, scanProgress, ct);
        refineProgress?.Report(100);
        return cuts;
    }

    /// <summary>全フレーム復号のフル検出。GPU 縮小 → GPU 自動 → CPU の順にフォールバックする。</summary>
    private async Task<List<TimeSpan>> DetectFullAsync(string inputPath, IProgress<int>? progress, CancellationToken ct)
    {
        var (exit, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.CudaDownscale, BlackDuration), progress, ct);
        if (exit != 0)
            (exit, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.HwAuto, BlackDuration), progress, ct);
        if (exit != 0)
            (_, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.Cpu, BlackDuration), progress, ct);

        return ParseBlackSegments(err).Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    private static async Task<(int ExitCode, string Stderr)> RunBlackDetectAsync(
        string inputPath, DetectPass pass, IProgress<int>? progress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        if (pass.Mode == DecodeMode.CudaDownscale)
        {
            // デコードしたフレームをGPUメモリに保持したまま scale_cuda で縮小するため、出力フォーマットも cuda にする
            psi.ArgumentList.Add("-hwaccel");
            psi.ArgumentList.Add("cuda");
            psi.ArgumentList.Add("-hwaccel_output_format");
            psi.ArgumentList.Add("cuda");
        }
        else if (pass.Mode == DecodeMode.HwAuto)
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
        var blackDetect = $"blackdetect=d={pass.BlackDuration.ToString(CultureInfo.InvariantCulture)}:pix_th={PixelThreshold.ToString(CultureInfo.InvariantCulture)}";
        // CUDA経路はGPU上で縮小→小さいフレームだけCPUへ転送(hwdownload)してから検出。それ以外は全画面で検出。
        psi.ArgumentList.Add(pass.Mode == DecodeMode.CudaDownscale
            ? $"scale_cuda={DetectWidth}:{DetectHeight},hwdownload,format=nv12,{blackDetect}"
            : blackDetect);
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // stderr を読み切る（black_start / black_end を後で抽出）。あわせて ffmpeg の Duration と time= から
        // 進捗（処理時刻/総尺）を算出し、開始/1秒ごと/完了の3回だけ通知する。
        var sb = new StringBuilder();
        double durationSec = 0, lastTimeSec = 0;
        using var ticker = new ProgressTicker(
            onStart: () => progress?.Report(0),
            onTick: () => { if (durationSec > 0) progress?.Report((int)Math.Clamp(lastTimeSec / durationSec * 100, 0, 100)); },
            onComplete: () => progress?.Report(100));

        var buffer = new char[4096];
        int read;
        while ((read = await ReadWithTimeoutAsync(process, buffer, linked.Token, ct)) > 0)
        {
            sb.Append(buffer, 0, read);
            // Duration は先頭付近に一度だけ出る。見つかるまでだけ全体を走査する。
            if (durationSec <= 0 && DurationRegex().Match(sb.ToString()) is { Success: true } dm)
                durationSec = ParseHms(dm);
            // time= は進捗表示（CR更新）で頻繁に出る。新しいチャンクだけ見て最後の値を採る。
            var chunk = new string(buffer, 0, read);
            var times = TimeRegex().Matches(chunk);
            if (times.Count > 0) lastTimeSec = ParseHms(times[^1]);
        }

        await process.WaitForExitAsync();
        return (process.ExitCode, sb.ToString());
    }

    private static double ParseHms(Match m) =>
        (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600)
        + (int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60)
        + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"Duration:\s*(\d+):(\d+):(\d+\.\d+)")]
    private static partial Regex DurationRegex();

    [GeneratedRegex(@"time=\s*(\d+):(\d+):(\d+\.\d+)")]
    private static partial Regex TimeRegex();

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

    private static List<BlackSegment> ParseBlackSegments(string output)
    {
        var regex = new Regex(@"black_start:(?<start>[\d.]+).*?black_end:(?<end>[\d.]+)", RegexOptions.Singleline);
        var segments = new List<BlackSegment>();

        foreach (Match match in regex.Matches(output))
        {
            var start = TimeSpan.FromSeconds(double.Parse(match.Groups["start"].Value, CultureInfo.InvariantCulture));
            var end = TimeSpan.FromSeconds(double.Parse(match.Groups["end"].Value, CultureInfo.InvariantCulture));
            segments.Add(new BlackSegment(start, end));
        }

        return segments;
    }
}
