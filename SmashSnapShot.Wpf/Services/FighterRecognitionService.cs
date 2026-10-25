using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 動画の対戦カード（VS 画面）から 1P/2P のキャラ名を推定する（PRC-09）。基準時刻を中心に元解像度のフレームを数枚取り出し、
/// 左右それぞれを OCR して多数決（<see cref="FighterNames.Vote"/>）で正式名に確定する。読めなければ null。
/// </summary>
public class FighterRecognitionService
{
    // 基準時刻からのずらし（秒）。火の粉や一瞬のブレに強くするため複数フレームで多数決する。
    private static readonly double[] Offsets = [-1.0, -0.5, 0.0, 0.5, 1.0];

    private readonly VideoCutterService _cutter = new();
    private readonly OcrService _ocr = new();

    /// <summary>
    /// <paramref name="baseTimeSec"/> を中心に、[<paramref name="minTimeSec"/>, <paramref name="maxTimeSec"/>] の範囲で
    /// フレームを取り出して推定する。OCR が使えない環境では (null, null)。
    /// </summary>
    public async Task<(string? Left, string? Right)> RecognizeAsync(string videoPath, double baseTimeSec, double minTimeSec,
        double maxTimeSec, CancellationToken ct = default)
    {
        if (!OcrService.IsAvailable)
        {
            return (null, null);
        }

        var dir = Path.Combine(AppPaths.TempRoot, "ocrframes", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var lefts = new List<IReadOnlyList<string>>();
            var rights = new List<IReadOnlyList<string>>();
            var times = Offsets
                .Select(o => Math.Round(Math.Clamp(baseTimeSec + o, minTimeSec, Math.Max(minTimeSec, maxTimeSec)), 2))
                .Distinct()
                .ToList();
            for (var i = 0; i < times.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var frame = Path.Combine(dir, $"f{i}.jpg");
                try
                {
                    await _cutter.ExtractFrameAsync(videoPath, times[i], frame, width: 0, ct); // width<=0 ＝元解像度
                    if (!File.Exists(frame))
                    {
                        continue;
                    }

                    var (left, right, _, _) = await _ocr.DetectFightersAsync(frame);
                    lefts.Add(left);
                    rights.Add(right);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 取り出せない・読めないフレームは捨てて残りで多数決する
                    AppLog.Warn("Fighter.Frame", $"{Path.GetFileName(videoPath)} at={times[i]:F1}s: {ex.Message}");
                }
            }

            return (FighterNames.Vote(lefts), FighterNames.Vote(rights));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* 一時フレームの削除失敗は無視 */ }
        }
    }
}
