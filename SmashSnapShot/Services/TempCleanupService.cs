namespace SmashSnapShot.Services;

/// <summary>
/// 一時ディレクトリ（%TEMP%\SmashSnapShot）の古いジョブ残骸を定期削除する。
/// 処理失敗やアプリ強制終了で取りこぼした入力動画・サムネイル・zipを回収し、
/// ディスク埋め尽くしを防ぐ。
/// </summary>
public class TempCleanupService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    private readonly ILogger<TempCleanupService> _logger;

    public TempCleanupService(ILogger<TempCleanupService> logger) => _logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                CleanupOnce();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "一時ファイルのクリーンアップに失敗しました");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }

    private void CleanupOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), "SmashSnapShot");
        if (!Directory.Exists(root)) return;

        var cutoff = DateTime.UtcNow - MaxAge;

        foreach (var dir in Directory.GetDirectories(root))
        {
            if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
            {
                try { Directory.Delete(dir, true); }
                catch (Exception ex) { _logger.LogDebug(ex, "削除失敗: {Dir}", dir); }
            }
        }

        foreach (var file in Directory.GetFiles(root))
        {
            if (System.IO.File.GetLastWriteTimeUtc(file) < cutoff)
            {
                try { System.IO.File.Delete(file); }
                catch (Exception ex) { _logger.LogDebug(ex, "削除失敗: {File}", file); }
            }
        }
    }
}
