using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 一時ディレクトリ（%TEMP%\SmashSnapShot）の古いジョブ残骸を起動時に削除する。
/// 処理失敗やアプリ強制終了で取りこぼした一時ファイルを回収し、ディスク埋め尽くしを防ぐ。
/// </summary>
public static class TempCleanup
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    public static void CleanupOld()
    {
        try
        {
            var root = Path.Combine(Path.GetTempPath(), "SmashSnapShot");
            if (!Directory.Exists(root)) return;

            var cutoff = DateTime.UtcNow - MaxAge;

            foreach (var dir in Directory.GetDirectories(root))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }

            foreach (var file in Directory.GetFiles(root))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }
        catch
        {
            // クリーンアップ失敗はアプリ動作に影響させない
        }
    }
}
