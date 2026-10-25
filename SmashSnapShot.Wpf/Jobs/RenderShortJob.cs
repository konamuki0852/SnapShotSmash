using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>書き出しジョブの結果（出力したショートと、試合 DB のショートの ID）。</summary>
public sealed record RenderOutcome(string OutputPath, long ShortId);

/// <summary>
/// ショートの書き出しジョブ（PRC-08）。編集状態のスナップショット（レンダリング要求）から 9:16 のショートを合成し、
/// カバー画像を埋め込み、試合 DB にショートを登録して元の試合をショート化済みにする。
/// オーバーレイ PNG 等の一時ファイルはこのジョブが所有し、終わったら消す（スタジオの寿命から独立）。
/// </summary>
public sealed class RenderShortJob(ShortFormRenderRequest request, double thumbnailTime, IReadOnlyList<string> ownedTempFiles,
    long? matchId, ShortRepository shorts)
{
    private readonly ShortFormRenderService _render = new();
    private readonly VideoCutterService _cutter = new();

    /// <summary>出力先（書き出し前に決めた名前）。</summary>
    public string OutputPath => request.OutputPath;

    /// <summary>ジョブキューに渡す本体。</summary>
    public async Task<object?> RunAsync(JobContext context)
    {
        var ct = context.Token;
        try
        {
            var folder = Path.GetDirectoryName(request.OutputPath)!;
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new Models.SaveRootUnavailableException(folder, ex.Message, ex);
            }

            var remaining = new RemainingEstimator();
            var progress = new CallbackProgress<int>(p =>
                context.Progress.Report(new JobProgress(p / 100.0, "書き出しています", Remaining: remaining.Remaining(p / 100.0))));
            await _render.RenderAsync(request, progress, ct).ConfigureAwait(false);

            var thumb = await EmbedCoverAsync(ct).ConfigureAwait(false);
            var shortId = shorts.Add(matchId, request.OutputPath, thumb, DateTime.Now);
            context.Progress.Report(new JobProgress(1, "書き出しました"));
            return new RenderOutcome(request.OutputPath, shortId);
        }
        catch
        {
            // 中止・失敗の書きかけは残さない
            try { if (File.Exists(request.OutputPath)) File.Delete(request.OutputPath); } catch { }
            throw;
        }
        finally
        {
            foreach (var file in ownedTempFiles)
            {
                try { File.Delete(file); } catch { /* 一時ファイルの削除失敗は無視 */ }
            }
        }
    }

    // 出力動画のカバー画像（本動画の指定時刻のフレーム）を永続サムネに複製し、mp4 に埋め込む。失敗しても本体は成功扱い。
    private async Task<string?> EmbedCoverAsync(CancellationToken ct)
    {
        var cover = Path.Combine(AppPaths.EnsureShortFormTempDir(), $"cover_{Guid.NewGuid():N}.jpg");
        try
        {
            await _cutter.ExtractFrameAsync(request.InputPath, thumbnailTime, cover, 1280, ct).ConfigureAwait(false);
            if (!File.Exists(cover))
            {
                return null;
            }

            ManagedThumbnailPaths.TryPersist(request.OutputPath, cover);
            await _cutter.EmbedThumbnailAsync(request.OutputPath, cover, ct).ConfigureAwait(false);
            var persisted = ManagedThumbnailPaths.For(request.OutputPath);
            return File.Exists(persisted) ? persisted : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Warn("Render.Cover", ex.Message);
            return null;
        }
        finally
        {
            try { File.Delete(cover); } catch { /* 一時ファイルの削除失敗は無視 */ }
        }
    }
}
