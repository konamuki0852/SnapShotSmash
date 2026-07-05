using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 作成動画ファイル管理（ファイル管理画面）向けの軽量サムネイルの保存先を、管理対象ファイルのパスから
/// 一意に決める（副作用なし）。実体の生成・複製は <see cref="TryPersist"/> や呼び出し側が行う。
/// </summary>
public static class ManagedThumbnailPaths
{
    /// <summary>管理対象ファイルのパスに対応する、永続サムネの保存先パス（存在するかは問わない）。</summary>
    public static string For(string managedFilePath) =>
        Path.Combine(AppPaths.EnsureManagedThumbsDir(), $"{StableKey(managedFilePath)}.jpg");

    /// <summary>
    /// 動画作成時に既に生成済みの画像（カットのサムネ、ショートのカバー画像等）を、
    /// ファイル管理用の永続サムネとして複製保存する。失敗しても致命的ではないため無視する
    /// （ファイル管理画面側が表示時に必要なら都度生成する）。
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
