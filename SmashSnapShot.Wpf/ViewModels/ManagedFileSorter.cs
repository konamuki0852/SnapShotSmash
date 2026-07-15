namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ファイル管理一覧のソート対象列。</summary>
public enum ManagedFileColumn
{
    Name,
    Modified,
    Duration,
    Size,
    Kind,
    Uploaded,
    Gsp,
}

/// <summary>
/// ファイル管理一覧の並べ替え（純粋ロジック）。列ごとに昇順/降順で安定ソートする。
/// サイズは実バイト、動画時間は秒で比較する（表示文字列では比較しない）。
/// </summary>
public static class ManagedFileSorter
{
    public static List<ManagedFileViewModel> Sort(
        IEnumerable<ManagedFileViewModel> items, ManagedFileColumn column, bool ascending)
    {
        ArgumentNullException.ThrowIfNull(items);

        IOrderedEnumerable<ManagedFileViewModel> ordered = column switch
        {
            ManagedFileColumn.Name => Order(items, i => i.FileName, ascending, StringComparer.OrdinalIgnoreCase),
            ManagedFileColumn.Modified => Order(items, i => i.LastWriteTime, ascending),
            ManagedFileColumn.Duration => Order(items, i => i.DurationSeconds, ascending),
            ManagedFileColumn.Size => Order(items, i => i.SizeBytes, ascending),
            ManagedFileColumn.Kind => Order(items, i => i.KindText, ascending, StringComparer.OrdinalIgnoreCase),
            ManagedFileColumn.Uploaded => Order(items, i => i.Uploaded, ascending),
            ManagedFileColumn.Gsp => Order(items, i => i.Gsp ?? -1, ascending),
            _ => Order(items, i => i.FileName, ascending, StringComparer.OrdinalIgnoreCase),
        };

        // 同値はファイル名で安定させる
        return ordered.ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IOrderedEnumerable<ManagedFileViewModel> Order<TKey>(
        IEnumerable<ManagedFileViewModel> items, Func<ManagedFileViewModel, TKey> key, bool ascending,
        IComparer<TKey>? comparer = null) =>
        ascending ? items.OrderBy(key, comparer) : items.OrderByDescending(key, comparer);
}
