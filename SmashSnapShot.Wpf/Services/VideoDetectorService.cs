using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Services;

/// <summary>検出された暗転区間（開始・終了）。試合の切れ目の候補になる。</summary>
public record BlackSegment(TimeSpan Start, TimeSpan End);

/// <summary>
/// FFmpeg の blackdetect で暗転区間を検出する。スマブラの試合間にある暗転を手がかりに、
/// 連続録画から試合のカット点を求める（進捗％つき・タイムアウト＋プロセスツリーKill付き）。
///
/// 高速化(B案): まず<b>キーフレームのみをCPU復号</b>して暗転をおおまかに探し（P/Bフレームを
/// 復号しないので大幅に省力）、見つかった各候補の<b>周辺だけ</b>を精密検出して境界を確定する。
/// これにより、全フレーム復号が律速だった検出時間を短縮しつつ、中点（カット点）の精度を保つ。
/// キーフレーム検出が使えない場合は従来のフル検出(A案)へフォールバックする。
/// </summary>
public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    // 暗転判定は平均輝度だけ見れば足りる。検出前に小さく縮小しておくと、
    // デコード後のCPUへの転送量とフィルタ処理が減る（特にGPU側で縮小できると効果大）。
    private const int DetectWidth = 128;
    private const int DetectHeight = 72;

    // 精密検出（リファイン）の前後マージン秒。粗検出の境界がキーフレーム位置にズレる分を吸収する。
    private const double RefineMargin = 1.5;

    // 長時間録画でも検出が終わらない場合の保険
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromHours(4);

    // デコード経路。
    private enum DecodeMode
    {
        CudaDownscale, // NVIDIA: GPUでデコード＆縮小し、小さいフレームだけCPUへ転送（A案）
        HwAuto,        // GPUデコード（自動選択）
        Cpu            // CPUデコード
    }

    /// <summary>1回の blackdetect 実行設定。</summary>
    /// <param name="Mode">デコード経路</param>
    /// <param name="KeyframeOnly">true なら -skip_frame nokey でキーフレームのみ復号</param>
    /// <param name="BlackDuration">blackdetect の d=（最小暗転長）</param>
    /// <param name="SeekStart">入力シーク開始秒（リファイン用。null で先頭から）</param>
    /// <param name="Duration">処理する秒数（リファイン用。null で最後まで）</param>
    private record DetectPass(DecodeMode Mode, bool KeyframeOnly, double BlackDuration, double? SeekStart, double? Duration);

    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        // 粗検出: キーフレームのみCPU復号で暗転候補を高速に洗い出す（d=0 で単独の黒キーフレームも拾う）。
        var (coarseExit, coarseErr) = await RunBlackDetectAsync(
            inputPath, progress, new DetectPass(DecodeMode.Cpu, KeyframeOnly: true, BlackDuration: 0, null, null), ct);

        // キーフレーム検出が走らなかった（コーデック非対応など）→ 従来のフル検出へ
        if (coarseExit != 0)
            return await DetectFullAsync(inputPath, progress, ct);

        var coarse = ParseBlackSegments(coarseErr);
        if (coarse.Count == 0)
            return new();

        // 精密化: 各候補の周辺だけを d=0.5 で精密検出し、実際の境界を求める。
        var refined = new List<BlackSegment>();
        foreach (var c in coarse)
        {
            ct.ThrowIfCancellationRequested();
            var start = Math.Max(0, c.Start.TotalSeconds - RefineMargin);
            var duration = (c.End - c.Start).TotalSeconds + RefineMargin * 2;
            var (_, err) = await RunBlackDetectAsync(
                inputPath, null, new DetectPass(DecodeMode.Cpu, KeyframeOnly: false, BlackDuration, start, duration), ct);

            // -ss で出力時刻が0起点になるため、検出値にシーク量を足して絶対時刻へ戻す。
            // 精密検出で d=0.5 を満たす暗転が無ければ、その候補は誤検出として捨てる。
            foreach (var seg in ParseBlackSegments(err))
                refined.Add(new BlackSegment(
                    seg.Start + TimeSpan.FromSeconds(start),
                    seg.End + TimeSpan.FromSeconds(start)));
        }

        // 隣接候補のリファイン窓が重なって同じ暗転を二重検出することがあるのでマージする。
        var merged = MergeSegments(refined);
        return merged.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    /// <summary>従来方式（全フレーム復号のフル検出）。キーフレーム粗検出が使えない場合のフォールバック。</summary>
    private async Task<List<TimeSpan>> DetectFullAsync(string inputPath, IProgress<int>? progress, CancellationToken ct)
    {
        var (exit, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.CudaDownscale, false, BlackDuration, null, null), ct);
        if (exit != 0)
            (exit, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.HwAuto, false, BlackDuration, null, null), ct);
        if (exit != 0)
            (_, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.Cpu, false, BlackDuration, null, null), ct);

        return ParseBlackSegments(err).Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    /// <summary>開始順に並べ、近接（0.1秒以内）・重複する区間を1つに統合する。</summary>
    private static List<BlackSegment> MergeSegments(List<BlackSegment> segments)
    {
        if (segments.Count == 0) return segments;
        var sorted = segments.OrderBy(s => s.Start).ToList();
        var result = new List<BlackSegment> { sorted[0] };
        foreach (var s in sorted.Skip(1))
        {
            var last = result[^1];
            if (s.Start <= last.End + TimeSpan.FromSeconds(0.1))
                result[^1] = new BlackSegment(last.Start, s.End > last.End ? s.End : last.End);
            else
                result.Add(s);
        }
        return result;
    }

    private static async Task<(int ExitCode, string Stderr)> RunBlackDetectAsync(string inputPath, IProgress<int>? progress, DetectPass pass, CancellationToken ct = default)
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
        if (pass.KeyframeOnly)
        {
            // キーフレーム(I)だけを復号し、P/Bフレームの復号を省く（CPU復号時に大幅な省力）
            psi.ArgumentList.Add("-skip_frame");
            psi.ArgumentList.Add("nokey");
        }
        if (pass.SeekStart is { } ss)
        {
            // 入力シーク（-i より前）。既定の accurate_seek により出力は指定秒から始まり、時刻は0起点になる。
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(ss.ToString(CultureInfo.InvariantCulture));
        }
        // ローカルファイル以外（http/hls等）をファイル内部から参照させない（SSRF対策）
        psi.ArgumentList.Add("-protocol_whitelist");
        psi.ArgumentList.Add("file,pipe");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        if (pass.Duration is { } dur)
        {
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(dur.ToString(CultureInfo.InvariantCulture));
        }
        psi.ArgumentList.Add("-vf");
        var blackDetect = $"blackdetect=d={pass.BlackDuration.ToString(CultureInfo.InvariantCulture)}:pix_th={PixelThreshold.ToString(CultureInfo.InvariantCulture)}";
        // CUDA経路はGPU上で縮小→小さいフレームだけCPUへ転送(hwdownload)してから検出
        psi.ArgumentList.Add(pass.Mode == DecodeMode.CudaDownscale
            ? $"scale_cuda={DetectWidth}:{DetectHeight},hwdownload,format=nv12,{blackDetect}"
            : blackDetect);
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
