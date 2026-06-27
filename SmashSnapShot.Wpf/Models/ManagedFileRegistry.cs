namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 作成ファイル登録（ENT-06）の純粋ロジック。パスをキー（大文字小文字無視＝Windows のファイルシステムに合わせる）に
/// 重複排除する。副作用（永続化）は呼び出し側（AppSettings）が担う。
/// </summary>
public static class ManagedFileRegistry
{
    /// <summary>
    /// 同一パスの登録があれば種別を更新し（アップロード状態は維持）、無ければ追加する。
    /// </summary>
    public static void Upsert(IList<ManagedFileEntry> entries, string path, string kind)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var existing = entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            entries.Add(new ManagedFileEntry { Path = path, Kind = kind, Uploaded = false });
        }
        else
        {
            existing.Kind = kind;
        }
    }
}
