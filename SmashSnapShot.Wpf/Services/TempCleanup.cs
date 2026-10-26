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
            var root = AppPaths.TempRoot;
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

    /// <summary>
    /// 一時ディレクトリの中身をすべて消し、消した大きさ（バイト）を返す（設定の「一時ファイルを掃除」）。
    /// 使用中で消せないものは残す。処理中のジョブ・確認待ちの録画が無いときに呼ぶ。
    /// </summary>
    public static long CleanAll()
    {
        var root = AppPaths.TempRoot;
        if (!Directory.Exists(root))
        {
            return 0;
        }

        long freed = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                var length = new FileInfo(file).Length;
                File.Delete(file);
                freed += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 使用中のファイルは残す
            }
        }

        foreach (var dir in Directory.GetDirectories(root))
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 中に残ったファイルがあるフォルダは残す
            }
        }

        return freed;
    }
}
