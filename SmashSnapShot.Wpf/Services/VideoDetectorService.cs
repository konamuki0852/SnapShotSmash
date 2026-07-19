using System.Diagnostics;
using System.Globalization;
using System.IO;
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
/// 避けつつ、キーフレーム間隔より短い暗転も取りこぼさない。パケット取得が使えない場合や、
/// パケット走査で切れ目が1つも得られなかった場合（<b>CBR エンコードでは暗転フレームも一定サイズに
/// パディングされ「小さいパケット」にならず、粗検出が暗転を捉えられない</b>）は、
/// 従来のフル検出（全フレーム blackdetect）へフォールバックする。
/// </summary>
public class VideoDetectorService
{
    // スマブラの試合間は通常1秒以上の暗転
    private const double BlackDuration = 0.5;
    private const double PixelThreshold = 0.10;

    // 精密検出で blackdetect に渡す領域を画面中央の一部に絞る（面積比）。
    // 復号量は変わらないがフィルタの画素処理が軽くなる。候補は粗検出で「フレーム全体が暗い」と
    // 判定済みなので、中央だけを見ても暗転は捉えられ、黒いゲーム内オブジェクトによる誤検出も起きない。
    // 小さすぎると暗転前後のフェード境界の判定がブレやすいので、面積10%（各辺 √0.10 ≈ 0.316）に留める。
    private const double CenterDetectAreaFraction = 0.10;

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
    /// <param name="Crop">true なら中央 <see cref="CenterDetectAreaFraction"/> だけを blackdetect に渡す（精密検出用）</param>
    private record DetectPass(DecodeMode Mode, double BlackDuration, double? SeekStart, double? Duration, bool Crop = false);

    /// <summary>
    /// カット点（暗転の中点）を求める。進捗は2系統で通知する：
    /// <paramref name="scanProgress"/> ＝ ① 粗検出（ffprobe走査）の <c>pos</c> 処理済みバイト/全体バイト（0-100）、
    /// <paramref name="refineProgress"/> ＝ ② 精密検出の完了候補数/総数（0-100。並列でも正確）。
    /// 走査と精密検出は所要が大きく違う（mp4は走査がほぼ一瞬）ため、別々のバーに割り当てられるよう分けてある。
    /// </summary>
    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, IProgress<int>? scanProgress = null, IProgress<int>? refineProgress = null, CancellationToken ct = default)
    {
        // ① 粗検出: ffprobeのパケット走査で暗転候補を全フレーム分解能で洗い出す。単一プロセスの順次読みなので
        // pos（バイト位置）が「処理済みの末尾」を正しく指す → byte進捗(0-100)を出せる。
        var candidates = await DetectDarkRunCandidatesAsync(inputPath, scanProgress, ct);
        if (candidates is null)
        {
            var full = await DetectFullAsync(inputPath, ct); // パケット取得不可 → 従来のフル検出
            refineProgress?.Report(100);
            return full;
        }

        // ② 精密化: 候補がある場合のみ実行して切れ目（暗転の中点）を得る。
        var cuts = candidates.Count > 0
            ? await RefineCandidatesAsync(inputPath, candidates, refineProgress, ct)
            : new List<TimeSpan>();

        // ③ フォールバック: 粗検出→精密検出で切れ目が1つも得られなかったとき。
        // CBR エンコードでは暗転フレームも一定サイズにパディングされ「小さいパケット」にならないため、
        // 粗検出が暗転を捉えられず候補0（または精密検出で全滅）になり得る。実際には暗転がある動画を
        // 誤って1本（分割なし）にしないよう、復号ベースのフル検出で確認する。
        if (cuts.Count == 0)
        {
            refineProgress?.Report(0);
            var full = await DetectFullAsync(inputPath, ct);
            refineProgress?.Report(100);
            return full;
        }

        return cuts;
    }

    /// <summary>
    /// 各暗転候補の周辺だけを blackdetect で精密検出し、切れ目（暗転の中点）の一覧を返す。
    /// 候補は独立なので並列実行する。進捗は「完了した候補数/総数」で通知する（並列でも正確）。
    /// </summary>
    private async Task<List<TimeSpan>> RefineCandidatesAsync(
        string inputPath, List<BlackSegment> candidates, IProgress<int>? refineProgress, CancellationToken ct)
    {
        // 通知はリアルタイムでなく、開始/1秒ごと/完了の3回だけ（ループ側は done を増やすだけ）。
        int done = 0;
        using var ticker = new ProgressTicker(
            onStart: () => refineProgress?.Report(0),
            onTick: () => refineProgress?.Report(done * 100 / candidates.Count),
            onComplete: () => refineProgress?.Report(100));

        using var sem = new SemaphoreSlim(RefineParallelism);
        var tasks = candidates.Select(async c =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var start = Math.Max(0, c.Start.TotalSeconds - RefineMargin);
                var duration = (c.End - c.Start).TotalSeconds + RefineMargin * 2;
                var (_, err) = await RunBlackDetectAsync(
                    inputPath, new DetectPass(DecodeMode.Cpu, BlackDuration, start, duration, Crop: true), ct);

                // -ss で出力時刻が0起点になるため、検出値にシーク量を足して絶対時刻へ戻す。
                // 精密検出で d=0.5 を満たす暗転が無ければ、その候補は誤検出として捨てる。
                var segs = ParseBlackSegments(err)
                    .Select(seg => new BlackSegment(
                        seg.Start + TimeSpan.FromSeconds(start),
                        seg.End + TimeSpan.FromSeconds(start)))
                    .ToList();

                Interlocked.Increment(ref done); // 値の更新のみ（通知はTimer）
                return segs;
            }
            catch (OperationCanceledException) { throw; }
            catch { return new List<BlackSegment>(); } // この候補だけ諦め、他の候補は活かす
            finally { sem.Release(); }
        });

        var refined = (await Task.WhenAll(tasks)).SelectMany(s => s).ToList();

        // 隣接候補のリファイン窓が重なって同じ暗転を二重検出することがあるのでマージする。
        var merged = MergeSegments(refined);
        return merged.Select(s => s.Start + (s.End - s.Start) / 2).ToList();
    }

    /// <summary>
    /// ffprobe でパケット(pts/size/flags/pos)を取得し、小さいパケットが続く区間＝暗転候補を返す。
    /// 出力を1行ずつ流し読みし、<c>pos</c>（ファイル内バイト位置）でスキャン進捗(0-100)を <paramref name="scanProgress"/> へ通知する。
    /// 失敗（ffprobe不可・タイムアウト以外のエラー等）の場合は null を返し、呼び出し側でフル検出にフォールバックさせる。
    /// </summary>
    private static async Task<List<BlackSegment>?> DetectDarkRunCandidatesAsync(string inputPath, IProgress<int>? scanProgress, CancellationToken ct)
    {
        long fileSize;
        try { fileSize = new FileInfo(inputPath).Length; } catch { fileSize = 0; }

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
            "-show_entries", "packet=pts_time,size,flags,pos",
            "-of", "csv=p=0",
            inputPath
        })
            psi.ArgumentList.Add(a);

        // 各行: "pts_time,size,flags,pos"（例 "1.001000,8234,K__,12393"）。pts が N/A の行は捨てる。
        var packets = new List<(double Pts, long Size, bool IsKey)>();
        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
            FFmpegLocator.LowerPriority(process);
            using var timeoutCts = new CancellationTokenSource(DetectTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

            long maxPos = 0;
            // 進捗はリアルタイム算出せず、開始時/1秒ごと/完了時の3回だけ通知する。
            // ループ側は maxPos を更新するだけ、Timer が pos（処理済みバイト）/ファイルサイズ を算出して通知。
            using var ticker = new ProgressTicker(
                onStart: () => scanProgress?.Report(0),
                onTick: () => scanProgress?.Report(fileSize > 0 ? (int)Math.Min(100, maxPos * 100 / fileSize) : 0),
                onComplete: () => scanProgress?.Report(100));
            try
            {
                // ReadToEnd だと進捗が出せないため、1行ずつ流し読みして最大 pos を更新する
                while (await process.StandardOutput.ReadLineAsync(linked.Token) is { } line)
                {
                    var parts = line.Split(',');
                    if (parts.Length < 4) continue;
                    if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var pts)) continue;
                    if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)) continue;
                    packets.Add((pts, size, parts[2].Contains('K')));

                    // 並列でない単一順次スキャンなので、最大 pos が「処理済みの末尾」を表す（値の更新のみ）。
                    if (long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pos) && pos > maxPos)
                        maxPos = pos;
                }
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                return null; // タイムアウト → フル検出へ
            }

            await process.WaitForExitAsync();
            if (process.ExitCode != 0) return null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }

        if (packets.Count == 0) return null;

        return DarkRunFinder.Find(packets, DarkSizeFactor, DarkMinRunSeconds)
            .Select(r => new BlackSegment(TimeSpan.FromSeconds(r.Start), TimeSpan.FromSeconds(r.End)))
            .ToList();
    }

    /// <summary>従来方式（全フレーム復号のフル検出）。パケット候補検出が使えない場合のフォールバック。</summary>
    private async Task<List<TimeSpan>> DetectFullAsync(string inputPath, CancellationToken ct)
    {
        var (exit, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.CudaDownscale, BlackDuration, null, null), ct);
        if (exit != 0)
            (exit, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.HwAuto, BlackDuration, null, null), ct);
        if (exit != 0)
            (_, err) = await RunBlackDetectAsync(inputPath, new DetectPass(DecodeMode.Cpu, BlackDuration, null, null), ct);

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

    private static async Task<(int ExitCode, string Stderr)> RunBlackDetectAsync(string inputPath, DetectPass pass, CancellationToken ct = default)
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
        string vf;
        if (pass.Mode == DecodeMode.CudaDownscale)
        {
            // CUDA経路はGPU上で縮小→小さいフレームだけCPUへ転送(hwdownload)してから検出
            vf = $"scale_cuda={DetectWidth}:{DetectHeight},hwdownload,format=nv12,{blackDetect}";
        }
        else if (pass.Crop)
        {
            // 中央の一部だけを blackdetect に渡す（x,y 省略で中央。デコードは全フレームだが検出フィルタが軽くなる）
            var side = Math.Sqrt(CenterDetectAreaFraction).ToString("0.###", CultureInfo.InvariantCulture);
            vf = $"crop=iw*{side}:ih*{side},{blackDetect}";
        }
        else
        {
            vf = blackDetect;
        }
        psi.ArgumentList.Add(vf);
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // stderr を読み切る（black_start / black_end を後で抽出する）
        var sb = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await ReadWithTimeoutAsync(process, buffer, linked.Token, ct)) > 0)
            sb.Append(buffer, 0, read);

        await process.WaitForExitAsync();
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
