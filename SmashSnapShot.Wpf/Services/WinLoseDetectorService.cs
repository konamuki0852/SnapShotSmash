using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>1 クリップ分の勝敗判定結果（成功＝判定が完了。手動時は新パス）。</summary>
public record WinLoseResult(string InputPath, bool Success, MatchOutcome Outcome, string? NewPath, string Message);

/// <summary>
/// 試合の勝敗（1P 視点）を映像から判定する（PRC-14/FN-22）。試合末尾の「白地に勝者のマーク」の色
/// （赤=勝ち／青=負け）を数えて多数決で決める。末尾 30 秒だけを 10fps・192×108・生 RGB で取り出すため速い。
/// 判定の計算は純粋ロジック <see cref="WinLoseDetection"/>（テスト対象）に委譲する。
/// </summary>
public class WinLoseDetectorService
{
    // 末尾から走査する秒数（マークは終わり 8〜13 秒前に出る）。
    private const double WinLoseTailSeconds = 30;
    private const int WinLoseFps = 10;
    private const int Width = 192;
    private const int Height = 108;
    private const int FrameBytes = Width * Height * 3; // rgb24

    // 走査が終わらない場合の保険（末尾のみなので短めで十分）。
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 元動画の区間 [startSec, endSec] の**末尾**を勝敗判定する（分割保存時の自動判定用）。
    /// 区間末尾から最大 <see cref="WinLoseTailSeconds"/> 秒を走査する。
    /// </summary>
    public async Task<MatchOutcome> DetectOutcomeInRangeAsync(string inputPath, double startSec, double endSec, CancellationToken ct = default)
    {
        var inv = CultureInfo.InvariantCulture;
        var tailStart = Math.Max(startSec, endSec - WinLoseTailSeconds);
        var window = endSec - tailStart;
        if (window <= 0)
        {
            return MatchOutcome.Unknown;
        }

        var psi = BuildFfmpeg();
        var a = psi.ArgumentList;
        a.Add("-hide_banner"); a.Add("-nostdin");
        a.Add("-ss"); a.Add(tailStart.ToString(inv));
        a.Add("-protocol_whitelist"); a.Add("file,pipe");
        a.Add("-i"); a.Add(inputPath);
        a.Add("-t"); a.Add(window.ToString(inv));
        AddOutputArgs(a);
        return await RunAndDecideAsync(psi, ct);
    }

    /// <summary>カット済みクリップ（1 試合）の末尾を勝敗判定する（手動一括用）。末尾シーク <c>-sseof</c> で末尾 30 秒を走査する。</summary>
    public async Task<MatchOutcome> DetectOutcomeAsync(string clipPath, CancellationToken ct = default)
    {
        var inv = CultureInfo.InvariantCulture;
        var psi = BuildFfmpeg();
        var a = psi.ArgumentList;
        a.Add("-hide_banner"); a.Add("-nostdin");
        a.Add("-sseof"); a.Add((-WinLoseTailSeconds).ToString(inv));
        a.Add("-protocol_whitelist"); a.Add("file,pipe");
        a.Add("-i"); a.Add(clipPath);
        AddOutputArgs(a);
        return await RunAndDecideAsync(psi, ct);
    }

    /// <summary>1 クリップを判定し、勝ち/負けならファイル名に `_W`/`_L` を付与（既存は置換）、登録（ENT-06）を更新する。</summary>
    public async Task<WinLoseResult> DetectAndRenameAsync(string clipPath, CancellationToken ct = default)
    {
        MatchOutcome outcome;
        try
        {
            outcome = await DetectOutcomeAsync(clipPath, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error("WinLose.Detect", ex);
            return new(clipPath, false, MatchOutcome.Unknown, null, "判定中にエラーが発生しました（技術詳細はログ参照）。");
        }

        var token = WinLoseParsing.ToToken(outcome);
        var newPath = WinLoseParsing.ApplyToFileName(clipPath, outcome);

        // ファイル名が変わらない（判定不可で元々サフィックス無し／同じ結果）場合は登録の勝敗だけ最新化する。
        if (string.Equals(newPath, clipPath, StringComparison.OrdinalIgnoreCase))
        {
            AppSettings.Instance.RenameManagedFile(clipPath, clipPath, winLose: token);
            return new(clipPath, true, outcome, clipPath, Describe(outcome));
        }

        if (File.Exists(newPath))
        {
            return new(clipPath, false, outcome, null, "同名のファイルが既に存在するため変更できませんでした。"); // ERR-11
        }

        try
        {
            File.Move(clipPath, newPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("WinLose.Rename", ex);
            return new(clipPath, false, outcome, null, "ファイル名を変更できませんでした（他アプリで使用中の可能性）。"); // ERR-11
        }

        // 永続サムネはパス由来のキーなので旧→新へ移す（失敗しても次回表示時に再生成される）。
        try
        {
            var oldThumb = ManagedThumbnailPaths.For(clipPath);
            if (File.Exists(oldThumb))
            {
                File.Move(oldThumb, ManagedThumbnailPaths.For(newPath), overwrite: true);
            }
        }
        catch { /* サムネ追従の失敗は致命的でないため無視 */ }

        AppSettings.Instance.RenameManagedFile(clipPath, newPath, winLose: token);
        return new(clipPath, true, outcome, newPath, Describe(outcome));
    }

    private static string Describe(MatchOutcome outcome) => outcome switch
    {
        MatchOutcome.Win => "勝ち",
        MatchOutcome.Lose => "負け",
        _ => "判定不可",
    };

    private static ProcessStartInfo BuildFfmpeg() => new(FFmpegLocator.FFmpegPath)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    private static void AddOutputArgs(Collection<string> a)
    {
        a.Add("-an"); // 音声不要
        a.Add("-vf"); a.Add($"fps={WinLoseFps},scale={Width}:{Height}");
        a.Add("-pix_fmt"); a.Add("rgb24");
        a.Add("-f"); a.Add("rawvideo");
        a.Add("-");
    }

    /// <summary>ffmpeg を実行し、生 RGB フレームを 1 枚ずつ分類して多数決で勝敗を返す。</summary>
    private static async Task<MatchOutcome> RunAndDecideAsync(ProcessStartInfo psi, CancellationToken ct)
    {
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。FFmpegがインストールされているか確認してください。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(DetectTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        // stderr は並行で読み捨てる（読まないとパイプが詰まり ffmpeg がデッドロックする）。
        var drain = process.StandardError.ReadToEndAsync(linked.Token);

        var frames = new List<FrameColor>();
        var buffer = new byte[FrameBytes];
        var stream = process.StandardOutput.BaseStream;
        try
        {
            while (true)
            {
                try
                {
                    await stream.ReadExactlyAsync(buffer, linked.Token);
                }
                catch (EndOfStreamException)
                {
                    break; // 末尾（半端なフレームは捨てる）
                }

                frames.Add(WinLoseDetection.ClassifyFrame(buffer, Width, Height));
            }
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            throw new InvalidOperationException("勝敗判定がタイムアウトしました。");
        }

        await process.WaitForExitAsync(CancellationToken.None);
        try { await drain; } catch { /* stderr 読み捨ての失敗は無視 */ }
        return WinLoseDetection.Decide(frames);
    }
}
