using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>OCR の確認結果（SCR-06）: 1P（左）・2P（右）で読み取った文字と、切り出し画像。</summary>
/// <param name="Left">1P 側で読み取った文字（対応表の「読み取った文字」に入れる値）。</param>
/// <param name="Right">2P 側で読み取った文字。</param>
/// <param name="Images">切り出し・前処理の画像。</param>
public sealed record OcrCheckReport(IReadOnlyList<string> Left, IReadOnlyList<string> Right, IReadOnlyList<OcrDebugImage> Images)
{
    /// <summary>OCR が使えない・フレームを取り出せなかったときの空の結果。</summary>
    public static OcrCheckReport Empty { get; } = new([], [], []);
}

/// <summary>
/// 試合ファイルの対戦カードで OCR を試し、読み取った文字と切り出し画像を確認用に作る（設定の「OCR 画像を確認」・SCR-06）。
/// 画像は一時フォルダに置く（起動時の掃除で 1 日後に消える）。
/// </summary>
public static class OcrCheck
{
    /// <summary>試合ファイルの冒頭（対戦カードの時刻）のフレームで OCR する。OCR が使えなければ空。</summary>
    public static async Task<OcrCheckReport> BuildAsync(string clipPath)
    {
        if (!OcrService.IsAvailable)
        {
            return OcrCheckReport.Empty;
        }

        var cutter = new VideoCutterService();
        var duration = await cutter.GetDurationAsync(clipPath);
        var dir = Path.Combine(AppPaths.NewWorkDir(), "ocrcheck");
        Directory.CreateDirectory(dir);
        var frame = Path.Combine(dir, "frame.jpg");
        await cutter.ExtractFrameAsync(clipPath, Math.Clamp(AnalysisRules.VsCardOffsetSeconds, 0, Math.Max(0, duration)), frame, width: 0);
        var (left, right, _, debug) = await new OcrService().DetectFightersAsync(frame, dir);
        return new OcrCheckReport(left, right, debug);
    }
}
