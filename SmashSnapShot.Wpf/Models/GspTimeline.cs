namespace SmashSnapShot.Wpf.Models;

/// <summary>1 つの画面から読めた世界戦闘力（自分キャラの値）と総合世界戦闘力。読めなかった方は null。</summary>
public readonly record struct GspValues(long? Gsp, long? Total)
{
    /// <summary>どちらも読めていない。</summary>
    public static GspValues None { get; } = default;
}

/// <summary>
/// 録画の 1 区間。試合以外の区間は読めた値（<see cref="Read"/>）を、試合はその試合の自分キャラ（<see cref="MyFighter"/>。分からなければ null）を持つ。
/// </summary>
public readonly record struct GspReading(bool IsMatch, GspValues Read = default, string? MyFighter = null);

/// <summary>
/// 世界戦闘力を試合へ割り当てる（PRC-13 範囲モード。純粋ロジック）。区間を時系列に見て、
/// <list type="bullet">
/// <item>世界戦闘力はキャラごとの値なので、直前の試合以降に読めた値（＝その試合の前のキャラ選択の値）があればその試合に割り当て、
/// そのキャラの現在の値とする。読めた値が無ければ<b>同じキャラ</b>の現在の値を流用し、録画の中にまだ無ければ
/// <c>previousGsp(キャラ)</c>（それより前に保存した同じキャラの試合で直近の値）を使う。自分キャラが分からない試合には
/// 直前に読めた値だけを割り当てる（別キャラの値を入れない）。</item>
/// <item>総合世界戦闘力はキャラによらないので、読めたら現在の値を更新し、読めなければ前の値（最初は <c>previousTotal</c>）を流用する。</item>
/// </list>
/// </summary>
public static class GspTimeline
{
    /// <summary>各区間の割り当て結果（入力と同じ並び。試合以外の区間は空）。</summary>
    public static GspValues[] Assign(IReadOnlyList<GspReading> segments, Func<string, long?>? previousGsp = null, long? previousTotal = null)
    {
        var result = new GspValues[segments.Count];
        var byFighter = new Dictionary<string, long?>(StringComparer.Ordinal);
        long? fresh = null;
        var total = previousTotal;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (!segment.IsMatch)
            {
                fresh = segment.Read.Gsp ?? fresh;
                total = segment.Read.Total ?? total;
                continue;
            }

            long? gsp;
            if (segment.MyFighter is not { } fighter)
            {
                gsp = fresh;
            }
            else if (fresh is not null)
            {
                gsp = byFighter[fighter] = fresh;
            }
            else
            {
                if (!byFighter.TryGetValue(fighter, out gsp))
                {
                    gsp = byFighter[fighter] = previousGsp?.Invoke(fighter);
                }
            }

            fresh = null;
            result[i] = new GspValues(gsp, total);
        }

        return result;
    }
}
