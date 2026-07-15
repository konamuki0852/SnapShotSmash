using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>1 クリップ分の GSP 抽出結果（成功時は新パスと値、失敗時は理由）。</summary>
public record GspExtractionResult(string InputPath, bool Success, long? Gsp, string? NewPath, string Message);

/// <summary>
/// 選択されたカット動画から世界戦闘力（GSP）を抽出してファイル名に付与する（PRC-13）。
/// 試合クリップの冒頭付近に写るキャラ選択画面を疎サンプリングで探し、
/// 固定領域 OCR（<see cref="GspOcrService"/>）で数値を読み、確定したら
/// リネームして作成ファイル登録（ENT-06）を更新する。
/// </summary>
public class GspExtractionService
{
    // キャラ選択画面は数秒〜数十秒続くため疎サンプルで足りる
    private const double SampleStartSeconds = 0.5;
    private const double SampleIntervalSeconds = 2.0;
    private const double SampleMaxSeconds = 30.0;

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
    /// 冒頭 0.5 秒から 2 秒間隔（最大 30 秒）でフレームを取り出して領域 OCR し、GSP を確定する。
    /// 2 フレームで同値が得られたら即確定（1 桁誤読の対策）。単発候補のみなら
    /// （書式＋領域＋ラベルの三重検証済みのため）その値を採用。異なる値の混在は曖昧として不採用。
    /// </summary>
    private async Task<long?> DetectGspAsync(string videoPath, CancellationToken ct)
    {
        var duration = await _cutter.GetDurationAsync(videoPath, ct);
        var end = duration > 0 ? Math.Min(SampleMaxSeconds, duration) : SampleMaxSeconds;
        var frameDir = AppPaths.EnsureGspTempDir();
        var framePath = Path.Combine(frameDir, $"{Guid.NewGuid():N}.jpg");

        var candidates = new List<long>();
        try
        {
            for (var at = SampleStartSeconds; at <= end; at += SampleIntervalSeconds)
            {
                ct.ThrowIfCancellationRequested();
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
            }
        }
        finally
        {
            try { File.Delete(framePath); } catch { /* 一時ファイルの削除失敗は無視 */ }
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
