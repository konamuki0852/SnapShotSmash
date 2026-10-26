using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 試合ファイルの対戦カードで OCR を試し、切り出し画像と認識結果を確認用に作る（設定の「OCR 画像を確認」・SCR-06）。
/// 画像は一時フォルダに置く（起動時の掃除で 1 日後に消える）。
/// </summary>
public static class OcrCheck
{
    /// <summary>試合ファイルの冒頭（対戦カードの時刻）のフレームで OCR し、確認用の画像を返す。OCR が使えなければ空。</summary>
    public static async Task<IReadOnlyList<OcrDebugImage>> BuildAsync(string clipPath)
    {
        if (!OcrService.IsAvailable)
        {
            return [];
        }

        var cutter = new VideoCutterService();
        var duration = await cutter.GetDurationAsync(clipPath);
        var dir = Path.Combine(AppPaths.NewWorkDir(), "ocrcheck");
        Directory.CreateDirectory(dir);
        var frame = Path.Combine(dir, "frame.jpg");
        await cutter.ExtractFrameAsync(clipPath, Math.Clamp(AnalysisRules.VsCardOffsetSeconds, 0, Math.Max(0, duration)), frame, width: 0);
        var (_, _, _, debug) = await new OcrService().DetectFightersAsync(frame, dir);
        return debug;
    }
}
