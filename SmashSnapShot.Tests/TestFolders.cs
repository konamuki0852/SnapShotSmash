using System.IO;
using Microsoft.Data.Sqlite;

namespace SmashSnapShot.Tests;

/// <summary>テスト用の一時フォルダの後片付け。</summary>
internal static class TestFolders
{
    /// <summary>
    /// 一時フォルダを消す。試合 DB の接続プールを空にし、裏のジョブの完了通知（DB を読む）がまだ接続を持っていれば、
    /// 少し待って繰り返す。
    /// </summary>
    public static void Delete(string dir)
    {
        for (var attempt = 0; ; attempt++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(50);
            }
        }
    }
}
