using System.Diagnostics;
using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// FFmpeg/ffprobe を使った動画操作のまとめ役：無劣化カット（-c copy）、サムネ抽出、
/// mp4カバー埋め込み、対戦カード生成、尺・解像度の取得。各呼び出しはタイムアウト＋プロセスツリーKill付き。
/// </summary>
public class VideoCutterService
{
    // FFmpegが応答しなくなった場合の保険（プロセスツリーごとKill）
    private static readonly TimeSpan CutTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan ThumbnailTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(60);

    public async Task<List<string>> CutAsync(
        string inputPath,
        List<TimeSpan> cutPoints,
        string outputDir,
        string baseFileName,
        IProgress<(int current, int total)>? progress = null,
        CancellationToken ct = default)
    {
        var segments = BuildSegments(cutPoints);
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var outputFiles = new List<string>();

        for (int i = 0; i < segments.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((i + 1, segments.Count));
            var (start, end) = segments[i];
            var matchNumber = (i + 1).ToString("D3");
            var outFile = Path.Combine(outputDir, $"{timestamp}_{baseFileName}_match_{matchNumber}.mp4");

            var args = new List<string>
            {
                "-hide_banner", "-nostdin",
                "-protocol_whitelist", "file,pipe",
                "-i", inputPath,
                "-ss", start.TotalSeconds.ToString("F3"),
            };
            if (end.HasValue)
            {
                args.Add("-to");
                args.Add(end.Value.TotalSeconds.ToString("F3"));
            }
            args.AddRange(["-c", "copy", "-avoid_negative_ts", "make_zero", "-y", outFile]);

            await RunFFmpegAsync(args, CutTimeout, ct: ct);
            outputFiles.Add(outFile);
        }

        return outputFiles;
    }

    private static List<(TimeSpan Start, TimeSpan? End)> BuildSegments(List<TimeSpan> cutPoints)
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

    // 試合冒頭で対戦キャラが大きく映る（VS画面＝対戦カード）のは各シーン開始から3秒後で固定
    public const double ThumbnailAtSeconds = 3.0;

    /// <summary>シーン開始3秒後（対戦キャラが大きく映る位置）からサムネイルJPEGを生成する</summary>
    public async Task CreateThumbnailAsync(string videoPath, string outputJpg, CancellationToken ct = default)
    {
        var duration = await GetDurationAsync(videoPath, ct);
        // 3秒地点を基本に。短いシーンは中間、1秒未満は先頭フレーム（フレーム欠落回避）
        var at = duration > ThumbnailAtSeconds ? ThumbnailAtSeconds
               : duration > 1 ? duration / 2 : 0;
        var args = new List<string>
        {
            "-hide_banner", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-ss", at.ToString("F1"),
            "-i", videoPath,
            "-frames:v", "1",
            "-vf", "scale=640:-2",
            "-y", outputJpg
        };
        await RunFFmpegAsync(args, ThumbnailTimeout, ct: ct);
    }

    /// <summary>
    /// 動画の指定時間(秒)のフレームを1枚JPEGで取り出す（サムネイル指定・レビュー用）。
    /// <paramref name="width"/> が 0 以下のときは縮小せず元解像度のまま出力する（OCR の精度向上用）。
    /// </summary>
    public async Task ExtractFrameAsync(string videoPath, double atSeconds, string outputJpg, int width = 640, CancellationToken ct = default)
    {
        var duration = await GetDurationAsync(videoPath, ct);
        // 末尾ぴったりはフレームが無いことがあるので少し内側へクランプ
        var at = Math.Clamp(atSeconds, 0, duration > 0.1 ? duration - 0.05 : 0);
        var args = new List<string>
        {
            "-hide_banner", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-ss", at.ToString("F3"),
            "-i", videoPath,
            "-frames:v", "1",
        };
        if (width > 0)
        {
            args.Add("-vf");
            args.Add($"scale={width}:-2");
        }
        args.AddRange(["-y", outputJpg]);
        await RunFFmpegAsync(args, ThumbnailTimeout, ct: ct);
    }

    // 対戦カードに使うフレームの縦比率（上から7/8＝キャラのほとんどを映す）
    public const double MatchupCropRatio = 7.0 / 8.0;

    /// <summary>対戦カード（VS画面）に使うフレーム時刻（秒）。総尺が3秒以下なら中間。</summary>
    public static double MatchupTimeFor(double durationSeconds) =>
        durationSeconds > ThumbnailAtSeconds ? ThumbnailAtSeconds : durationSeconds / 2;

    /// <summary>
    /// 対戦カード用ストリップを生成する。シーン開始3秒後（対戦キャラが大きく映る）のフレームを
    /// 幅1080にスケールし、上7/8（顔から下半身近くまで）をクロップしてPNG出力する。
    /// </summary>
    public async Task CreateMatchupCardAsync(string videoPath, string outputPng)
    {
        var duration = await GetDurationAsync(videoPath);
        var at = MatchupTimeFor(duration);
        var args = new List<string>
        {
            "-hide_banner", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-ss", at.ToString("F1"),
            "-i", videoPath,
            "-frames:v", "1",
            "-vf", "scale=1080:-2,crop=iw:floor(ih*7/8/2)*2:0:0",
            "-y", outputPng
        };
        await RunFFmpegAsync(args, ThumbnailTimeout);
    }

    /// <summary>サムネイルをmp4にカバー画像として埋め込む（エクスプローラー等のプレビュー用）</summary>
    public async Task EmbedThumbnailAsync(string videoPath, string thumbJpg, CancellationToken ct = default)
    {
        var tempOut = videoPath + ".tmp.mp4";
        var args = new List<string>
        {
            "-hide_banner", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-i", videoPath,
            "-i", thumbJpg,
            "-map", "0", "-map", "1:v",
            "-c", "copy",
            "-disposition:v:1", "attached_pic",
            "-y", tempOut
        };

        var (exitCode, _) = await RunFFmpegAsync(args, CutTimeout, throwOnError: false, ct: ct);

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

    /// <summary>X共有用などの範囲指定カット（再エンコードなし・無劣化）</summary>
    public async Task CutClipAsync(string inputPath, string outputPath, double startSec, double endSec, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-hide_banner", "-nostdin",
            "-protocol_whitelist", "file,pipe",
            "-i", inputPath,
            "-ss", startSec.ToString("F3"),
            "-to", endSec.ToString("F3"),
            "-c", "copy", "-avoid_negative_ts", "make_zero",
            "-y", outputPath
        };
        await RunFFmpegAsync(args, CutTimeout, ct: ct);
    }

    /// <summary>映像の幅・高さを取得する（ショート化のレイアウト計算用）</summary>
    public async Task<(int Width, int Height)> GetVideoSizeAsync(string videoPath)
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
            "-protocol_whitelist", "file,pipe",
            "-select_streams", "v:0",
            "-show_entries", "stream=width,height",
            "-of", "csv=p=0:s=x",
            videoPath
        })
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
        FFmpegLocator.LowerPriority(process);
        var outputTask = process.StandardOutput.ReadToEndAsync();
        using var cts = new CancellationTokenSource(ProbeTimeout);
        try { await process.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { process.Kill(entireProcessTree: true); } catch { } return (0, 0); }

        var parts = (await outputTask).Trim().Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
            return (w, h);
        return (0, 0);
    }

    public async Task<double> GetDurationAsync(string videoPath, CancellationToken ct = default)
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
            "-protocol_whitelist", "file,pipe",
            "-show_entries", "format=duration",
            "-of", "default=noprint_wrappers=1:nokey=1",
            videoPath
        })
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
        FFmpegLocator.LowerPriority(process);
        var outputTask = process.StandardOutput.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(ProbeTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            return 0; // タイムアウトは0扱い（従来動作）
        }

        var output = await outputTask;
        return double.TryParse(output.Trim(), out var d) ? d : 0;
    }

    /// <summary>
    /// 映像の平均フレームレート（fps）を取得する。ffprobe の <c>avg_frame_rate</c>（"60/1" や "30000/1001" の分数）を
    /// パースして返す。取得・解釈できないときは 0 を返す（呼び出し側でフォールバックする）。
    /// </summary>
    public async Task<double> GetFpsAsync(string videoPath, CancellationToken ct = default)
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
            "-protocol_whitelist", "file,pipe",
            "-select_streams", "v:0",
            "-show_entries", "stream=avg_frame_rate",
            "-of", "default=noprint_wrappers=1:nokey=1",
            videoPath
        })
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("ffprobeの起動に失敗しました。");
        FFmpegLocator.LowerPriority(process);
        var outputTask = process.StandardOutput.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(ProbeTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            return 0; // タイムアウトは0扱い（呼び出し側でフォールバック）
        }

        // "num/den" 形式。den=0 や解釈不能は 0 を返す。
        var text = (await outputTask).Trim();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var parts = text.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out var num)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out var den)
            && den > 0 && num > 0)
        {
            return num / den;
        }
        return double.TryParse(text, System.Globalization.NumberStyles.Float, inv, out var single) && single > 0 ? single : 0;
    }

    /// <summary>
    /// FFmpegを実行する。stderrは並行して読み続ける
    /// （読み取らないとパイプバッファが詰まりFFmpegがデッドロックする）。
    /// 引数はArgumentListで渡し、シェル解釈やオプション誤認を防ぐ。
    /// タイムアウト時はプロセスツリーごとKillする。
    /// </summary>
    private static async Task<(int ExitCode, string Stderr)> RunFFmpegAsync(
        IReadOnlyList<string> args, TimeSpan timeout, bool throwOnError = true, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。");
        FFmpegLocator.LowerPriority(process);
        var stderrTask = process.StandardError.ReadToEndAsync();

        // タイムアウトとユーザーのキャンセルを併せて監視する
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            throw new InvalidOperationException($"FFmpegが{timeout.TotalMinutes:F0}分以内に完了しなかったため中断しました。");
        }

        var stderr = await stderrTask;

        if (throwOnError && process.ExitCode != 0)
        {
            var tail = stderr.Length > 500 ? stderr[^500..] : stderr;
            throw new InvalidOperationException($"FFmpegエラー: {tail}");
        }

        return (process.ExitCode, stderr);
    }
}
