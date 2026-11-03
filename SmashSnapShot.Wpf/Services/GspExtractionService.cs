using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 録画・試合ファイルから世界戦闘力（GSP）を読み取る（PRC-13）。
/// 試合の冒頭付近に写る「READY to FIGHT」画面を冒頭密サンプリングで探し、
/// 固定領域 OCR（<see cref="GspOcrService"/>）で数値を読む。ファイル名への反映は呼び出し側（PRC-17）が行う。
/// </summary>
public class GspExtractionService
{
    // 「READY to FIGHT」画面（世界戦闘力）は短い（数フレーム〜数秒）ことがあり、クリップ冒頭に出る。
    // 取りこぼさないよう冒頭は密（0.5s間隔・12sまで）、以降は保険として粗（2s間隔・30sまで）に走査する。
    private const double SampleStartSeconds = 0.5;
    private const double DenseStepSeconds = 0.5;
    private const double DenseUntilSeconds = 12.0;
    private const double CoarseStepSeconds = 2.0;
    private const double SampleMaxSeconds = 30.0;
    // 区間の走査で、値を確定した後に値の読めないサンプルがこれだけ続いたら、世界戦闘力の出る画面を抜けたとみなして止める。
    private const int RangeStopAfterMisses = 4;

    /// <summary>走査するサンプル時刻（秒）。冒頭は密、以降は粗。</summary>
    private static IEnumerable<double> SampleTimes(double end)
    {
        for (var t = SampleStartSeconds; t <= Math.Min(DenseUntilSeconds, end); t += DenseStepSeconds)
        {
            yield return t;
        }

        for (var t = DenseUntilSeconds + CoarseStepSeconds; t <= end; t += CoarseStepSeconds)
        {
            yield return t;
        }
    }

    private readonly VideoCutterService _cutter = new();
    private readonly GspOcrService _ocr = new();

    /// <summary>
    /// クリップ冒頭を密（以降は粗）にサンプリングしてフレームを取り出し領域 OCR して GSP を確定する。
    /// 2 フレームで同値が得られたら即確定（1 桁誤読の対策）。単発候補のみなら
    /// （書式＋領域＋ラベルの三重検証済みのため）その値を採用。異なる値の混在は曖昧として不採用。
    /// </summary>
    public async Task<long?> DetectGspAsync(string videoPath, CancellationToken ct = default)
    {
        var duration = await _cutter.GetDurationAsync(videoPath, ct);
        var end = duration > 0 ? Math.Min(SampleMaxSeconds, duration) : SampleMaxSeconds;
        var frameDir = AppPaths.EnsureGspTempDir();

        var candidates = new List<long>();
        foreach (var at in SampleTimes(end))
        {
            ct.ThrowIfCancellationRequested();

            // OCR（BitmapDecoder）がフレーム画像を開いている間に次の ffmpeg 抽出が同じファイルを
            // 上書きしようとすると、ファイルロックで「Error muxing a packet」になり抽出が失敗する。
            // それを避けるため、サンプルごとに別ファイルに取り出して都度削除する。
            var framePath = Path.Combine(frameDir, $"{Guid.NewGuid():N}.jpg");
            try
            {
                // 元解像度（width<=0）で取り出す＝数字 1 文字あたりの画素を確保
                await _cutter.ExtractFrameAsync(videoPath, at, framePath, width: 0, ct);
                var (gsp, _) = await _ocr.ReadAsync(framePath, frameDir);
                if (gsp is long g)
                {
                    if (candidates.Contains(g))
                    {
                        return g;
                    }

                    candidates.Add(g);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 個別フレームの失敗（末尾超え・デコード不可等）は次のサンプルへ
                AppLog.Warn("Gsp.Frame", $"{Path.GetFileName(videoPath)} at={at:F1}s: {ex.Message}");
            }
            finally
            {
                try { File.Delete(framePath); } catch { /* 一時ファイルの削除失敗は無視 */ }
            }
        }

        return candidates.Distinct().Count() == 1 ? candidates[0] : null;
    }

    /// <summary>
    /// 元動画の指定区間 [startSec, endSec] を密（0.5s間隔）にサンプリングして GSP を検出する。
    /// 分割時に「試合判定されていないシーン（＝キャラ選択/READY to FIGHT が写る短い区間）」から
    /// 世界戦闘力を拾うために使う。見つからなければ null。
    /// キャラ選択画面ではカーソルが乗ったキャラの値が出るため、最初に確定した値では止めず、値の読める画面が続く間は
    /// 読み続けて最後に確定した値（＝最後に選んだキャラの値）を採る。カーソルが通り過ぎた別キャラの値を採らないため。
    /// </summary>
    public async Task<long?> DetectGspInRangeAsync(string videoPath, double startSec, double endSec, CancellationToken ct = default)
    {
        var frameDir = AppPaths.EnsureGspTempDir();
        var candidates = new List<long>();
        long? confirmed = null;
        var misses = 0;
        for (var at = Math.Max(0, startSec); at <= endSec; at += DenseStepSeconds)
        {
            ct.ThrowIfCancellationRequested();
            // フレーム上書きロックを避けるためサンプルごとに別ファイルへ取り出す
            var framePath = Path.Combine(frameDir, $"{Guid.NewGuid():N}.jpg");
            try
            {
                await _cutter.ExtractFrameAsync(videoPath, at, framePath, width: 0, ct);
                var (gsp, _) = await _ocr.ReadAsync(framePath, frameDir);
                if (gsp is long g)
                {
                    misses = 0;
                    if (candidates.Contains(g))
                    {
                        confirmed = g; // 2 回読めた値で確定（後でより新しい値が確定すれば置き換える）
                    }

                    candidates.Add(g);
                }
                else if (confirmed is not null && ++misses >= RangeStopAfterMisses)
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Warn("Gsp.Range", $"{Path.GetFileName(videoPath)} at={at:F1}s: {ex.Message}");
            }
            finally
            {
                try { File.Delete(framePath); } catch { /* 一時ファイルの削除失敗は無視 */ }
            }
        }

        return confirmed ?? (candidates.Distinct().Count() == 1 ? candidates[0] : null);
    }
}
