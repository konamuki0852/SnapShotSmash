using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>保存できなかった試合と理由。</summary>
public sealed record SaveFailure(int MatchNo, string TargetPath, string Message);

/// <summary>保存ジョブの結果（保存した試合の ID と、保存できなかった試合）。</summary>
public sealed record SaveOutcome(IReadOnlyList<long> SavedMatchIds, IReadOnlyList<SaveFailure> Failures);

/// <summary>
/// 保存ジョブ（PRC-05）。選んだ試合を 1 件ずつ、保存先に <c>.partial.mp4</c> で無劣化カット → サムネ埋め込み → 改名して確定し、
/// 試合 DB に登録する（1 試合＝1 トランザクション）。中止しても保存し終えた試合は残る。1 試合の失敗では止めず結果に残す。
/// 保存ルートが使えない・容量が尽きたときは全体を止める。<paramref name="markSplit"/> なら、1 試合以上を保存したとき
/// 元の録画を分割の記録（ENT-13）に <c>manual</c> で書く（自動分割は呼び出し側で <c>scheduled</c> を書く）。
/// </summary>
public sealed class SaveMatchesJob(AnalysisResult analysis, IReadOnlyList<SaveItem> items, MatchRepository matches, bool markSplit = true)
{
    private const string PartialSuffix = ".partial.mp4";

    // ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL
    private static readonly int[] DiskFullHResults = [unchecked((int)0x80070070), unchecked((int)0x80070027)];

    private readonly VideoCutterService _cutter = new();

    /// <summary>ジョブキューに渡す本体。</summary>
    public async Task<object?> RunAsync(JobContext context)
    {
        var ct = context.Token;
        var saved = new List<long>();
        var failures = new List<SaveFailure>();
        var thumbDir = AppPaths.NewWorkDir();
        Directory.CreateDirectory(thumbDir);
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = items[i];
                context.Progress.Report(new JobProgress((double)i / items.Count, "試合を保存しています", i + 1, items.Count));
                try
                {
                    saved.Add(await SaveOneAsync(item, thumbDir, ct).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !IsFatal(ex))
                {
                    AppLog.Error($"Save #{item.Segment.MatchNo}", ex);
                    failures.Add(new SaveFailure(item.Segment.MatchNo ?? 0, item.TargetPath, FriendlyError.Describe(ex).Summary));
                }
            }

            context.Progress.Report(new JobProgress(1, "保存しました", items.Count, items.Count));
            if (markSplit && saved.Count > 0)
            {
                MarkSplit(saved.Count);
            }

            return new SaveOutcome(saved, failures);
        }
        finally
        {
            try { Directory.Delete(thumbDir, recursive: true); } catch { /* 一時フォルダの削除失敗は無視 */ }
        }
    }

    private async Task<long> SaveOneAsync(SaveItem item, string thumbDir, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(item.TargetPath)!;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SaveRootUnavailableException(folder, ex.Message, ex);
        }

        var partial = Path.Combine(folder, Path.GetFileNameWithoutExtension(item.TargetPath) + PartialSuffix);
        TryDelete(partial);
        try
        {
            var segment = item.Segment;
            await _cutter.CutClipAsync(analysis.Recording.Path!, partial, segment.StartSec, segment.EndSec, ct,
                analysis.GameAudioTrack, analysis.AudioTrackCount).ConfigureAwait(false);

            // 解析時のサムネ（試合開始 3 秒後）を使う。無ければ切り出した試合から作る。
            var thumb = segment.ThumbPath;
            if (string.IsNullOrEmpty(thumb) || !File.Exists(thumb))
            {
                thumb = Path.Combine(thumbDir, $"{segment.Index}.jpg");
                try { await _cutter.CreateThumbnailAsync(partial, thumb, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { thumb = ""; }
            }

            if (File.Exists(thumb))
            {
                await _cutter.EmbedThumbnailAsync(partial, thumb, ct).ConfigureAwait(false);
            }

            File.Move(partial, item.TargetPath, overwrite: true);
            string? persistedThumb = null;
            if (File.Exists(thumb))
            {
                ManagedThumbnailPaths.TryPersist(item.TargetPath, thumb);
                persistedThumb = ManagedThumbnailPaths.For(item.TargetPath);
            }

            var recording = analysis.Recording;
            var entry = new MatchEntry(
                MatchNo: segment.MatchNo ?? 0,
                StartSec: segment.StartSec,
                EndSec: segment.EndSec,
                DurationSec: segment.DurationSec,
                PlayedAt: recording.RecordedAt.AddSeconds(segment.StartSec),
                ClipPath: item.TargetPath,
                ThumbPath: File.Exists(persistedThumb) ? persistedThumb : null,
                Info: item.Info);
            return matches.SaveMatch(recording, entry);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    private void MarkSplit(int savedCount)
    {
        var recording = analysis.Recording;
        if (recording.Path is not string path || recording.FileModifiedAt is not DateTime modified)
        {
            return;
        }

        try
        {
            matches.MarkSplit(path, modified, SplitSource.Manual, savedCount, DateTime.Now);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or IOException)
        {
            // 記録できなくても保存は成功のまま（次の自動分割で分け直すが、同名の試合はスキップされる）。
            AppLog.Error("SplitLog.Mark", ex);
        }
    }

    /// <summary>全体を止めるべき失敗（保存先が使えない・容量が尽きた）。</summary>
    internal static bool IsFatal(Exception ex) =>
        ex is SaveRootUnavailableException
        || (ex is IOException io && DiskFullHResults.Contains(io.HResult))
        || (ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase));

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* 消せない書きかけは次回の保存で上書きする */ }
    }
}
