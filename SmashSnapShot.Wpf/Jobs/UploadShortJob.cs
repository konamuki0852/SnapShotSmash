using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 投稿ジョブ（PRC-12）。利用者が確認した下書きでショートを YouTube に投稿し（レジューマブル）、成功したら試合 DB のショートを
/// 投稿済み（日時・動画 URL）にする。結果は動画 URL。
/// </summary>
public sealed class UploadShortJob(long shortId, string filePath, YouTubeUploadMetadata metadata, ShortRepository shorts)
{
    private readonly YouTubeUploadService _upload = new();

    /// <summary>ジョブキューで重複を防ぐ対象のキー。</summary>
    public IReadOnlyCollection<string> Keys => [$"short:{shortId}", filePath];

    /// <summary>ジョブキューに渡す本体。</summary>
    public async Task<object?> RunAsync(JobContext context)
    {
        var remaining = new RemainingEstimator();
        var progress = new CallbackProgress<double>(p =>
            context.Progress.Report(new JobProgress(p / 100.0, "投稿しています", Remaining: remaining.Remaining(p / 100.0))));
        var url = await _upload.UploadAsync(filePath, metadata, progress, context.Token).ConfigureAwait(false);
        shorts.SetUploaded(shortId, true, DateTime.Now, url);
        context.Progress.Report(new JobProgress(1, "投稿しました"));
        return url;
    }
}
