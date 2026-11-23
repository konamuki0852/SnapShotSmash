using System.Globalization;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 世界戦闘力の推移グラフの簡易な軸（SCR-16-I15。純粋ロジック）。縦軸はグラフの下端・上端の値、横軸は開始日と最新日。
/// 下端・上端は最小値・最大値から上下の幅の 1 割ほど広げ、きりのよい数（1・2・5×10 のべき）の刻みに丸める。
/// 折れ線はこの範囲で描くので、点が枠の端に重ならない。
/// </summary>
/// <param name="Bottom">グラフの下端の値。</param>
/// <param name="Top">グラフの上端の値。</param>
/// <param name="Start">最初の点の日付。</param>
/// <param name="End">最後の点の日付。</param>
public sealed record GspAxis(double Bottom, double Top, DateTime Start, DateTime End)
{
    /// <summary>最小値・最大値から上下に広げる割合（上下の幅に対して）。</summary>
    public const double MarginRatio = 0.1;

    /// <summary>下端・上端を丸めるときの目盛りの数（上下の幅をおよそこの数に分ける刻みにする）。</summary>
    private const int Divisions = 4;

    public string BottomText => GspParsing.Format((long)Math.Round(Bottom));

    public string TopText => GspParsing.Format((long)Math.Round(Top));

    public string StartText => Start.ToString("yyyy/M/d", CultureInfo.InvariantCulture);

    public string EndText => End.ToString("yyyy/M/d", CultureInfo.InvariantCulture);

    /// <summary>推移の点から軸を決める。点が 2 つ未満（線にならない）なら null。</summary>
    public static GspAxis? For(IReadOnlyList<GspPoint> points)
    {
        if (points.Count < 2)
        {
            return null;
        }

        double min = points.Min(p => p.Gsp), max = points.Max(p => p.Gsp);
        var range = max - min;
        // 値が全部同じでも上下に幅を取る（値の 0.1%・最低 1）
        var margin = range > 0 ? range * MarginRatio : Math.Max(Math.Abs(max) * 0.001, 1);
        var step = NiceStep((range + (2 * margin)) / Divisions);
        var bottom = Math.Floor((min - margin) / step) * step;
        var top = Math.Ceiling((max + margin) / step) * step;
        return new GspAxis(bottom, top, points[0].PlayedAt.Date, points[^1].PlayedAt.Date);
    }

    /// <summary>おおよその刻みを、1・2・5×10 のべきのうち以上で最も小さいものにする。</summary>
    internal static double NiceStep(double rough)
    {
        if (rough <= 0 || !double.IsFinite(rough))
        {
            return 1;
        }

        var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var fraction = rough / power;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
        return nice * power;
    }
}
