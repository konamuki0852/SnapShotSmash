using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// FFmpeg の音声無音検出（<c>silencedetect</c>）で試合の切れ目（カット点）を求める。
///
/// スマブラは試合の境目（暗転）で音声がゼロ近傍まで落ち、試合中の BGM は落ちない。この差を利用し、
/// 音量がしきい値（<see cref="DefaultSilenceNoiseDb"/> dB を既定に、呼び出し側＝UI で可変）を下回る区間＝切れ目とみなす。<b>音声だけを流すため
/// 映像の全フレーム復号が不要で、映像 blackdetect 方式に比べ桁違いに速い</b>（25 分の録画で数秒）。
/// 検出した無音区間は <see cref="SilenceDetection"/>（純粋ロジック）で結合し中点をカット点にする。
///
/// ※以前は映像の暗転（全フレーム blackdetect）で検出していたが、復号が律速で遅く、0.5 秒未満の短い暗転
///   （待機→対戦など）を取りこぼしていたため、音声の無音検出へ置き換えた。
/// </summary>
public partial class VideoDetectorService
{
    // 無音とみなす音量しきい値（dB）の既定値。試合中の BGM は -72dB を下回らず、暗転時のみ下回る（実測で校正）。
    // 実際に使う値は呼び出し側（UI で可変）から渡す。
    public const int DefaultSilenceNoiseDb = DetectionProfiles.StandardSilenceThresholdDb;

    // 無音とみなす最小継続（秒）。極小・短時間の暗転も拾えるよう短く取る（誤検出は厳しいしきい値側で抑える）。
    private const double SilenceMinDurationSec = 0.02;

    // 同一の暗転が音声の細かな揺れで複数区間に割れて検出されるため、この間隔以内は 1 つの切れ目に結合する（秒）。
    private const double MergeGapSeconds = 0.4;

    // 無音の継続下限（ミリ秒）の既定値。結合後の無音スパンがこの長さ（処理時にフレーム境界へ切り上げ）以上のときだけ
    // 切れ目として採用する。極短な誤検出や、待機→対戦のような短い暗転での細切れを除外する。実値は UI で可変・設定に永続化。
    public const int DefaultSilenceHoldMs = DetectionProfiles.StandardSilenceHoldMs;

    // 試合シーン冒頭を暗転（映像）で全数走査する秒数の既定値。無音がほぼ無い短い暗転（待機→対戦の直前など）を
    // 補って検出するための合わせ技。実値は UI で可変・設定に永続化。0 で無効。
    public const int DefaultBlackScanSeconds = DetectionProfiles.StandardBlackScanSeconds;

    // 暗転とみなす最小継続（ミリ秒）の既定値。短い暗転（数フレーム）も拾えるよう短く取る。
    // 実値は UI で可変・設定に永続化。blackdetect の d= に秒換算して渡す（blackdetect 側でフレーム量子化される）。
    public const int DefaultBlackHoldMs = DetectionProfiles.StandardBlackHoldMs;

    // 暗転画像検出（blackdetect）のパラメータ。
    private const double BlackPixThreshold = 0.10;     // 画素がこの値未満なら黒とみなす（pix_th=）
    private const double BlackMergeGapSeconds = 0.2;   // この間隔以内の黒区間は1つの切れ目に結合

    // 長時間録画でも検出が終わらない場合の保険（音声のみなので短めで十分）
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromHours(1);

    /// <summary>
    /// 無音検出によるカット点（無音区間の中点）を求める。<paramref name="scanProgress"/> に処理進捗（0-100＝処理時刻/総尺）を通知する。
    /// </summary>
    public async Task<List<TimeSpan>> DetectCutPointsAsync(string inputPath, int noiseDb, double minSilenceHoldSec, IProgress<int>? scanProgress = null, CancellationToken ct = default)
    {
        var stderr = await RunSilenceDetectAsync(inputPath, noiseDb, scanProgress, ct);
        return SilenceDetection.ToCutPoints(SilenceDetection.Parse(stderr), MergeGapSeconds, minSilenceHoldSec);
    }

    /// <summary>
    /// 指定区間 <paramref name="windowStartSec"/>〜(+<paramref name="windowSeconds"/>) を映像の暗転検出（blackdetect）で
    /// 全数走査し、見つかった暗転の中点（絶対秒）をカット点として返す。無音がほぼ無い短い暗転を拾うための補助。
    /// <paramref name="windowSeconds"/> が 0 以下なら空を返す。
    /// </summary>
    public async Task<List<TimeSpan>> DetectBlackCutsInWindowAsync(string inputPath, double windowStartSec, double windowSeconds, double blackMinDurationSec, IProgress<int>? scanProgress = null, CancellationToken ct = default)
    {
        if (windowSeconds <= 0) return new List<TimeSpan>();
        var stderr = await RunBlackDetectAsync(inputPath, windowStartSec, windowSeconds, blackMinDurationSec, scanProgress, ct);
        // black_start/end はウィンドウ先頭からの相対秒。windowStartSec を足して絶対秒にする。
        return BlackDetection.ToCutPoints(BlackDetection.Parse(stderr), windowStartSec, BlackMergeGapSeconds);
    }

    /// <summary>ffmpeg silencedetect を第1音声トラックに対して実行し、stderr（silence_start/end を含む）を返す。</summary>
    private static async Task<string> RunSilenceDetectAsync(string inputPath, int noiseDb, IProgress<int>? progress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        // ローカルファイル以外（http/hls等）をファイル内部から参照させない（SSRF対策）
        psi.ArgumentList.Add("-protocol_whitelist");
        psi.ArgumentList.Add("file,pipe");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        // 第1音声トラック（ゲーム音声）だけを対象にする
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:a:0");
        psi.ArgumentList.Add("-af");
        psi.ArgumentList.Add($"silencedetect=noise={noiseDb}dB:d={SilenceMinDurationSec.ToString(CultureInfo.InvariantCulture)}");
        // 映像は復号しない（高速化の要）
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // stderr を読み切る（silence_start / silence_end を後で抽出）。あわせて ffmpeg の Duration と time= から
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
        return sb.ToString();
    }

    /// <summary>
    /// 指定区間だけを映像の暗転検出（blackdetect）で走査し、stderr（black_start/black_end を含む）を返す。
    /// <c>-ss</c> を入力前に置く入力シークで対象秒数だけ復号するため、全尺の復号より速い。
    /// </summary>
    private static async Task<string> RunBlackDetectAsync(string inputPath, double startSec, double windowSec, double blackMinSec, IProgress<int>? progress, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        // 入力シーク（-i の前）で対象区間の先頭へ。black_start/end はここを 0 とした相対秒になる。
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(startSec.ToString(inv));
        psi.ArgumentList.Add("-protocol_whitelist");
        psi.ArgumentList.Add("file,pipe");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        // 走査する長さ（この秒数だけ復号する）
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add(windowSec.ToString(inv));
        // 音声は不要
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"blackdetect=d={blackMinSec.ToString(inv)}:pix_th={BlackPixThreshold.ToString(inv)}");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // 進捗は ffmpeg の time= から「処理時刻/走査秒数」を算出して通知（開始/1秒ごと/完了）。progress が null なら無効。
        var sb = new StringBuilder();
        double lastTimeSec = 0;
        using var ticker = new ProgressTicker(
            onStart: () => progress?.Report(0),
            onTick: () => { if (windowSec > 0) progress?.Report((int)Math.Clamp(lastTimeSec / windowSec * 100, 0, 100)); },
            onComplete: () => progress?.Report(100));

        var buffer = new char[4096];
        int read;
        while ((read = await ReadWithTimeoutAsync(process, buffer, linked.Token, ct)) > 0)
        {
            sb.Append(buffer, 0, read);
            // time= は進捗表示（CR更新）で頻繁に出る。新しいチャンクだけ見て最後の値を採る。
            var chunk = new string(buffer, 0, read);
            var times = TimeRegex().Matches(chunk);
            if (times.Count > 0) lastTimeSec = ParseHms(times[^1]);
        }
        await process.WaitForExitAsync();
        return sb.ToString();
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
            throw new InvalidOperationException("切れ目の検出がタイムアウトしました。");
        }
    }
}
