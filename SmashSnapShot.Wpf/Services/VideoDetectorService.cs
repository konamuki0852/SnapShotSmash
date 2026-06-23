using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>検出された暗転区間（開始・終了）。試合の切れ目の候補になる。</summary>
public record BlackSegment(TimeSpan Start, TimeSpan End);

/// <summary>
/// FFmpeg/ffprobe で暗転区間を検出する。スマブラの試合間にある暗転を手がかりに、
/// 連続録画から試合のカット点を求める（進捗％つき・タイムアウト＋プロセスツリーKill付き）。
///
/// 高速化: まず <b>ffprobe でパケットサイズだけ取得（復号せず＝高速・全フレーム分解能）</b>し、
/// 暗転フレームは極端に小さいパケットになることを利用して暗転候補を洗い出す（<see cref="DarkRunFinder"/>）。
/// 続いて各候補の<b>周辺だけ</b>を blackdetect で精密検出して境界を確定する。これにより全フレーム復号を
/// 避けつつ、キーフレーム間隔より短い暗転も取りこぼさない。パケット取得が使えない場合は
/// 従来のフル検出（全フレーム blackdetect）へフォールバックする。
/// </summary>
public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    // 暗転判定は平均輝度だけ見れば足りる。フル検出のフォールバック時、GPU側で縮小すると
    // デコード後のCPUへの転送量とフィルタ処理が減る。
    private const int DetectWidth = 128;
    private const int DetectHeight = 72;

    // 精密検出（リファイン）の前後マージン秒。候補境界のズレを吸収する。
    private const double RefineMargin = 1.5;

    // 暗転候補（パケットサイズが小さい区間）の判定パラメータ
    private const double DarkSizeFactor = 0.2;     // 非キーパケットサイズ中央値 × これ 未満を「小さい」とみなす
    private const double DarkMinRunSeconds = 0.3;  // 候補とみなす最小の連続時間

    // 精密検出(リファイン)の並列数。候補ごとに独立なのでCPUコアを活用する（C案）。
    private static readonly int RefineParallelism = Math.Max(2, Environment.ProcessorCount / 2);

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
    /// <param name="Mode">デコード経路</param>
    /// <param name="BlackDuration">blackdetect の d=（最小暗転長）</param>
    /// <param name="SeekStart">入力シーク開始秒（リファイン用。null で先頭から）</param>
    /// <param name="Duration">処理する秒数（リファイン用。null で最後まで）</param>
    private record DetectPass(DecodeMode Mode, double BlackDuration, double? SeekStart, double? Duration);

    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        // 粗検出: 復号せず ffprobe のパケットサイズから暗転候補を全フレーム分解能で洗い出す（短い暗転も拾える）。
        var candidates = await DetectDarkRunCandidatesAsync(inputPath, ct);
        if (candidates is null)
            return await DetectFullAsync(inputPath, progress, ct); // パケット取得不可 → 従来のフル検出

        if (candidates.Count == 0)
        {
            progress?.Report(100);
            return new();
        }

        // 精密化(C案): 各候補は独立なので、周辺だけの精密検出を並列実行する（CPUコアを活用）。
        using var sem = new SemaphoreSlim(RefineParallelism);
        int doneCount = 0;
        var tasks = candidates.Select(async c =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var start = Math.Max(0, c.Start.TotalSeconds - RefineMargin);
                var duration = (c.End - c.Start).TotalSeconds + RefineMargin * 2;
                var (_, err) = await RunBlackDetectAsync(
                    inputPath, null, new DetectPass(DecodeMode.Cpu, BlackDuration, start, duration), ct);

                // -ss で出力時刻が0起点になるため、検出値にシーク量を足して絶対時刻へ戻す。
                // 精密検出で d=0.5 を満たす暗転が無ければ、その候補は誤検出として捨てる。
                var segs = ParseBlackSegments(err)
                    .Select(seg => new BlackSegment(
                        seg.Start + TimeSpan.FromSeconds(start),
                        seg.End + TimeSpan.FromSeconds(start)))
                    .ToList();

                var d = Interlocked.Increment(ref doneCount);
                progress?.Report(Math.Min(99, d * 100 / candidates.Count));
                return segs;
            }
            catch (OperationCanceledException) { throw; }
            catch { return new List<BlackSegment>(); } // この候補だけ諦め、他の候補は活かす
            finally { sem.Release(); }
        });

        var refined = (await Task.WhenAll(tasks)).SelectMany(s => s).ToList();
        progress?.Report(100);

        // 隣接候補のリファイン窓が重なって同じ暗転を二重検出することがあるのでマージする。
        var merged = MergeSegments(refined);
        return merged.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    /// <summary>
    /// ffprobe でパケット(pts/size/flags)を取得し、小さいパケットが続く区間＝暗転候補を返す。
    /// 失敗（ffprobe不可・タイムアウト以外のエラー等）の場合は null を返し、呼び出し側でフル検出にフォールバックさせる。
    /// </summary>
    private static async Task<List<BlackSegment>?> DetectDarkRunCandidatesAsync(string inputPath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFprobePath)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-protocol_whitelist", "file,pipe",
            "-show_entries", "packet=pts_time,size,flags",
            "-of", "csv=p=0",
            inputPath
        })
            psi.ArgumentList.Add(a);

        string output;
        int exitCode;
        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
            var outputTask = process.StandardOutput.ReadToEndAsync();
            using var timeoutCts = new CancellationTokenSource(DetectTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);
            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                return null; // タイムアウト → フル検出へ
            }
            output = await outputTask;
            exitCode = process.ExitCode;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }

        if (exitCode != 0) return null;

        // 各行: "pts_time,size,flags"（例 "1.001000,8234,K__"）。pts が N/A の行は捨てる。
        var packets = new List<(double Pts, long Size, bool IsKey)>();
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Trim().Split(',');
            if (parts.Length < 3) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var pts)) continue;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)) continue;
            packets.Add((pts, size, parts[2].Contains('K')));
        }
        if (packets.Count == 0) return null;

        return DarkRunFinder.Find(packets, DarkSizeFactor, DarkMinRunSeconds)
            .Select(r => new BlackSegment(TimeSpan.FromSeconds(r.Start), TimeSpan.FromSeconds(r.End)))
            .ToList();
    }

    /// <summary>従来方式（全フレーム復号のフル検出）。パケット候補検出が使えない場合のフォールバック。</summary>
    private async Task<List<TimeSpan>> DetectFullAsync(string inputPath, IProgress<int>? progress, CancellationToken ct)
    {
        var (exit, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.CudaDownscale, BlackDuration, null, null), ct);
        if (exit != 0)
            (exit, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.HwAuto, BlackDuration, null, null), ct);
        if (exit != 0)
            (_, err) = await RunBlackDetectAsync(inputPath, progress, new DetectPass(DecodeMode.Cpu, BlackDuration, null, null), ct);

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
