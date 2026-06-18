namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 選択されたシーン区間を、**連続するものは1つに統合**した [Start, End] の一覧にする純粋ロジック。
/// 非選択（対戦以外）の区間は出力に含めないため、その分だけ実際のカット回数が減る。
/// 連続判定は「前区間の終端に次区間の始端がほぼ接している」かどうか（端数は <see cref="Eps"/> で吸収）。
/// </summary>
public static class SceneRangeMerger
{
    private const double Eps = 0.05;

    /// <summary>選択区間（同一動画内）を開始順に並べ、隣接・重複するものを統合して返す。</summary>
    public static List<(double Start, double End)> Merge(IEnumerable<(double Start, double End)> selected)
    {
        var sorted = selected
            .Select(s => (Start: Math.Min(s.Start, s.End), End: Math.Max(s.Start, s.End)))
            .OrderBy(s => s.Start)
            .ToList();

        var result = new List<(double Start, double End)>();
        foreach (var s in sorted)
        {
            if (result.Count > 0 && s.Start <= result[^1].End + Eps)
                result[^1] = (result[^1].Start, Math.Max(result[^1].End, s.End));
            else
                result.Add(s);
        }
        return result;
    }
}
