namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 作成ファイル登録（ENT-06）の純粋ロジック。パスをキー（大文字小文字無視＝Windows のファイルシステムに合わせる）に
/// 重複排除する。副作用（永続化）は呼び出し側（AppSettings）が担う。
/// </summary>
public static class ManagedFileRegistry
{
    /// <summary>
    /// 同一パスの登録があれば種別を更新し（アップロード状態は維持）、無ければ追加する。
    /// <paramref name="winLose"/> を渡した場合は勝敗（ENT-06 WinLose）も設定する。
    /// </summary>
    public static void Upsert(IList<ManagedFileEntry> entries, string path, string kind, string? winLose = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var existing = entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new ManagedFileEntry { Path = path, Kind = kind, Uploaded = false };
            entries.Add(existing);
        }
        else
        {
            existing.Kind = kind;
        }

        if (winLose is not null)
        {
            existing.WinLose = winLose;
        }
    }

    /// <summary>
    /// GSP 抽出・勝敗判定のリネームに合わせて登録パスを差し替える（Uploaded/Shorted/他は維持）。
    /// <paramref name="gsp"/>／<paramref name="winLose"/> は渡した方だけ設定する（null は据え置き）。
    /// 旧パスが未登録なら新パスでカットとして登録する（登録漏れの救済）。
    /// </summary>
    public static void Rename(IList<ManagedFileEntry> entries, string oldPath, string newPath, long? gsp = null, string? winLose = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (string.IsNullOrWhiteSpace(newPath))
        {
            return;
        }

        var entry = entries.FirstOrDefault(e => string.Equals(e.Path, oldPath, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            entry = new ManagedFileEntry { Path = newPath, Kind = ManagedFileKinds.Cut };
            entries.Add(entry);
        }
        else
        {
            entry.Path = newPath;
        }

        if (gsp is not null)
        {
            entry.Gsp = gsp;
        }

        if (winLose is not null)
        {
            entry.WinLose = winLose;
        }
    }
}
