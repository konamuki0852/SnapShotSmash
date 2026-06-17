namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>
/// 「残す範囲」の計算（頭/末尾トリミング ∧ 中間カットの補集合）。
/// ViewModel の状態に依存しない純粋ロジックとして切り出し、単体テスト可能にしている。
/// </summary>
public static class KeepRangeCalculator
{
    // この秒数以下の区間は無視する（端数・ゼロ幅の除去）
    private const double Eps = 0.05;

    /// <summary>有効な残す範囲の下限/上限（クランプ済み。<paramref name="trimEnd"/>≤0 は「末尾まで」）。</summary>
    public static (double Lo, double Hi) EffectiveBounds(double total, double trimStart, double trimEnd)
    {
        if (total <= 0) return (0, 0);
        var lo = Math.Clamp(trimStart, 0, total);
        var hi = trimEnd <= 0 ? total : Math.Clamp(trimEnd, 0, total);
        if (hi < lo) (lo, hi) = (hi, lo);
        return (lo, hi);
    }

    /// <summary>
    /// [trimStart,trimEnd] から中間カット(<paramref name="removes"/>)を除いた「残す区間」一覧を返す。
    /// removes は重なり・順不同でもよい（クランプ＋マージしてから補集合を取る）。
    /// </summary>
    public static List<(double Start, double End)> Compute(
        double total, double trimStart, double trimEnd, IEnumerable<(double Start, double End)> removes)
    {
        var (lo, hi) = EffectiveBounds(total, trimStart, trimEnd);
        if (hi - lo <= Eps) return new() { (lo, lo) };

        // 中間カット(除去区間)を残す範囲[lo,hi]内にクランプ
        var clamped = removes
            .Select(r => (Start: Math.Clamp(Math.Min(r.Start, r.End), lo, hi),
                          End: Math.Clamp(Math.Max(r.Start, r.End), lo, hi)))
            .Where(r => r.End - r.Start > Eps)
            .OrderBy(r => r.Start)
            .ToList();

        // 重なりをマージ
        var merged = new List<(double Start, double End)>();
        foreach (var r in clamped)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, r.End));
            else
                merged.Add(r);
        }

        // [lo,hi] から除去区間を引いた補集合 = 残す区間
        var keep = new List<(double, double)>();
        double cursor = lo;
        foreach (var r in merged)
        {
            if (r.Start - cursor > Eps) keep.Add((cursor, r.Start));
            cursor = r.End;
        }
        if (hi - cursor > Eps) keep.Add((cursor, hi));
        if (keep.Count == 0) keep.Add((lo, hi));
        return keep;
    }
}
