using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 試合・ショートの一覧に出す軽量サムネイルの保存先を、動画ファイルのパスから
/// 一意に決める（副作用なし）。実体の生成・複製は <see cref="TryPersist"/> や呼び出し側が行う。
/// </summary>
public static class ManagedThumbnailPaths
{
    /// <summary>管理対象ファイルのパスに対応する、永続サムネの保存先パス（存在するかは問わない）。</summary>
    public static string For(string managedFilePath) =>
        Path.Combine(AppPaths.EnsureManagedThumbsDir(), $"{StableKey(managedFilePath)}.jpg");

    /// <summary>
    /// 動画作成時に既に生成済みの画像（カットのサムネ、ショートのカバー画像等）を、
    /// 一覧用の永続サムネとして複製保存する。失敗しても致命的ではないため無視する
    /// （一覧ではサムネイルなしとして表示する）。
    /// </summary>
    public static void TryPersist(string managedFilePath, string sourceImagePath)
    {
        try
        {
            if (File.Exists(sourceImagePath))
            {
                File.Copy(sourceImagePath, For(managedFilePath), overwrite: true);
            }
        }
        catch { /* 永続化の失敗は致命的でないため無視 */ }
    }

    // パス文字列から安定したファイル名を作る（FNV-1a）。実行をまたいで同じ名前になる。
    private static string StableKey(string path)
    {
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;
        var seed = path.ToLowerInvariant();
        var hash = offset;
        foreach (var c in seed)
        {
            hash ^= c;
            hash *= prime;
        }
        return hash.ToString("x16");
    }
}
