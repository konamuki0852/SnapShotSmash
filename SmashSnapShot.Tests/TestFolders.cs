using System.IO;
using SmashSnapShot.Wpf.Data;

namespace SmashSnapShot.Tests;

/// <summary>テスト用の一時フォルダの後片付け。</summary>
internal static class TestFolders
{
    /// <summary>
    /// 一時フォルダを消す。フォルダ内の試合 DB の接続プールを空にし、裏のジョブの完了通知（DB を読む）がまだ接続を持っていれば、
    /// 少し待って繰り返す。全プールを空にすると、並行して走る別のテストの接続まで閉じてしまうので、フォルダ内の DB だけにする。
    /// </summary>
    public static void Delete(string dir)
    {
        for (var attempt = 0; ; attempt++)
        {
            foreach (var db in Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.db", SearchOption.AllDirectories) : [])
            {
                LibraryDb.ReleaseFile(db);
            }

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
