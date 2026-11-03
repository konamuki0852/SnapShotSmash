namespace SmashSnapShot.Wpf.Models;

/// <summary>録画の 1 区間と、その区間で読めた世界戦闘力（試合以外の区間だけ読む。読めなければ null）。</summary>
public readonly record struct GspReading(bool IsMatch, long? Read);

/// <summary>
/// 世界戦闘力を試合へ割り当てる（PRC-13 範囲モード。純粋ロジック）。区間を時系列に見て、試合以外の区間で読めたら
/// 「現在の世界戦闘力」を更新し、読めなければ前の値を流用して、その後の試合に割り当てる。最初に読めるまでの試合は
/// <c>initial</c>（それまでに保存した試合で直近の世界戦闘力。無ければ空）。
/// </summary>
public static class GspTimeline
{
    /// <summary>各区間の割り当て結果（入力と同じ並び。試合以外の区間はその時点の現在値）。</summary>
    public static long?[] Assign(IReadOnlyList<GspReading> segments, long? initial = null)
    {
        var result = new long?[segments.Count];
        var current = initial;
        for (var i = 0; i < segments.Count; i++)
        {
            if (!segments[i].IsMatch && segments[i].Read is long read)
            {
                current = read;
            }

            result[i] = current;
        }

        return result;
    }
}
