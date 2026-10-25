using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>1 クリップ分の GSP 抽出結果（成功時は新パスと値、失敗時は理由）。</summary>
public record GspExtractionResult(string InputPath, bool Success, long? Gsp, string? NewPath, string Message);

/// <summary>
/// 選択されたカット動画から世界戦闘力（GSP）を抽出してファイル名に付与する（PRC-13）。
/// 試合クリップの冒頭付近に写るキャラ選択画面を冒頭密サンプリングで探し、
/// 固定領域 OCR（<see cref="GspOcrService"/>）で数値を読み、確定したら
/// リネームして作成ファイル登録（ENT-06）を更新する。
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

    /// <summary>1 クリップから GSP を抽出し、成功時はリネームと登録更新まで行う。個別の失敗は結果で返す（例外にしない）。</summary>
    public async Task<GspExtractionResult> ExtractAndRenameAsync(string videoPath, CancellationToken ct = default)
    {
        long? value;
        try
        {
            value = await DetectGspAsync(videoPath, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error("Gsp.Extract", ex);
            return new(videoPath, false, null, null, "読み取り中にエラーが発生しました（技術詳細はログ参照）。");
        }

        if (value is not long gsp)
        {
            return new(videoPath, false, null, null, "キャラ選択画面（世界戦闘力）を検出できませんでした。");
        }

        return Rename(videoPath, gsp);
    }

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
    /// </summary>
    public async Task<long?> DetectGspInRangeAsync(string videoPath, double startSec, double endSec, CancellationToken ct = default)
    {
        var frameDir = AppPaths.EnsureGspTempDir();
        var candidates = new List<long>();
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
                AppLog.Warn("Gsp.Range", $"{Path.GetFileName(videoPath)} at={at:F1}s: {ex.Message}");
            }
            finally
            {
                try { File.Delete(framePath); } catch { /* 一時ファイルの削除失敗は無視 */ }
            }
        }

        return candidates.Distinct().Count() == 1 ? candidates[0] : null;
    }

    /// <summary>ファイル名に `_GSP数字` を付与（既存は置換）し、永続サムネと登録（ENT-06）を追従させる。</summary>
    private static GspExtractionResult Rename(string videoPath, long gsp)
    {
        var newPath = GspParsing.ApplyToFileName(videoPath, gsp);
        if (string.Equals(newPath, videoPath, StringComparison.OrdinalIgnoreCase))
        {
            // すでに同じ GSP が付与済み。登録の値だけ最新化する
            AppSettings.Instance.RenameManagedFile(videoPath, newPath, gsp);
            return new(videoPath, true, gsp, newPath, "すでに同じ GSP が付与されています。");
        }

        if (File.Exists(newPath))
        {
            return new(videoPath, false, gsp, null, "同名のファイルが既に存在するため変更できませんでした。"); // ERR-11
        }

        try
        {
            File.Move(videoPath, newPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Gsp.Rename", ex);
            return new(videoPath, false, gsp, null, "ファイル名を変更できませんでした（他アプリで使用中の可能性）。"); // ERR-11
        }

        // 永続サムネはパス由来のキーなので旧→新へ移す（失敗しても次回表示時に再生成される）
        try
        {
            var oldThumb = ManagedThumbnailPaths.For(videoPath);
            if (File.Exists(oldThumb))
            {
                File.Move(oldThumb, ManagedThumbnailPaths.For(newPath), overwrite: true);
            }
        }
        catch { /* サムネ追従の失敗は致命的でないため無視 */ }

        AppSettings.Instance.RenameManagedFile(videoPath, newPath, gsp);
        return new(videoPath, true, gsp, newPath, "GSP を付与しました。");
    }
}
