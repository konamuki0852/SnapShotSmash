namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 動画パケットのサイズ列から「暗転候補」区間を見つける純粋ロジック。
///
/// 暗転フレームは情報量がほぼ無いため**極端に小さいパケット**になる。これを手がかりに、
/// 小さい非キーパケットが一定時間続く区間を候補とする（復号せずに ffprobe のパケットサイズだけで
/// 全フレーム分解能の候補が得られるため、キーフレーム間隔より短い暗転も取りこぼさない）。
/// キーフレーム(I)は暗転でも比較的大きいので「透過」扱い（小ささを要求せず、連続も切らない）。
///
/// ここで得るのはあくまで**候補**で、実際の暗転かどうか・正確な境界は後段の精密検出で確定する。
/// </summary>
public static class DarkRunFinder
{
    /// <summary>
    /// 小さいパケットが続く区間（暗転候補）を返す。
    /// </summary>
    /// <param name="packets">(表示時刻秒, パケットサイズ, キーフレームか)。順不同で可（内部で時刻昇順に並べ替える）。</param>
    /// <param name="sizeFactor">「小さい」と見なす閾値＝非キーパケットサイズの中央値 × この係数。</param>
    /// <param name="minRunSeconds">候補とみなす最小の連続時間。</param>
    public static List<(double Start, double End)> Find(
        IReadOnlyList<(double Pts, long Size, bool IsKey)> packets,
        double sizeFactor = 0.2,
        double minRunSeconds = 0.3)
    {
        var result = new List<(double, double)>();
        if (packets.Count < 2) return result;

        var sorted = packets.OrderBy(p => p.Pts).ToList();

        // 閾値: 非キーパケットサイズの中央値 × 係数（非キーが無ければ全体で代用）
        var basis = sorted.Where(p => !p.IsKey).Select(p => p.Size).OrderBy(s => s).ToList();
        if (basis.Count == 0)
            basis = sorted.Select(p => p.Size).OrderBy(s => s).ToList();
        double median = basis[basis.Count / 2];
        double threshold = Math.Max(1, median * sizeFactor);

        int? runStart = null;
        for (int i = 0; i < sorted.Count; i++)
        {
            // キーフレームは透過（連続を切らない）。非キーは閾値未満なら「小さい」。
            bool small = sorted[i].IsKey || sorted[i].Size < threshold;
            if (small)
            {
                runStart ??= i;
            }
            else
            {
                if (runStart is int s) TryAdd(sorted, s, i - 1, minRunSeconds, result);
                runStart = null;
            }
        }
        if (runStart is int last) TryAdd(sorted, last, sorted.Count - 1, minRunSeconds, result);

        return result;
    }

    private static void TryAdd(
        List<(double Pts, long Size, bool IsKey)> sorted, int from, int to,
        double minRunSeconds, List<(double, double)> result)
    {
        // 小さい非キーパケットを1つも含まない区間（キーフレームだけ等）は暗転とみなさない
        bool hasNonKey = false;
        for (int i = from; i <= to; i++)
            if (!sorted[i].IsKey) { hasNonKey = true; break; }
        if (!hasNonKey) return;

        var start = sorted[from].Pts;
        var end = sorted[to].Pts;
        if (end - start >= minRunSeconds)
            result.Add((start, end));
    }
}
