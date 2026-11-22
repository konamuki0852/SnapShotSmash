namespace SmashSnapShot.Wpf.Models;

/// <summary>統計・一覧の期間（SCR-16-I07）。</summary>
public enum StatsPeriod
{
    Today,

    /// <summary>今週（月曜 0 時から）。</summary>
    ThisWeek,

    /// <summary>今月（1 日 0 時から）。</summary>
    ThisMonth,

    Last30Days,
    All,
}

/// <summary>期間の範囲 [From, To)。null は制限なし。</summary>
public readonly record struct PeriodRange(DateTime? From, DateTime? To);

/// <summary>期間の概要（試合数・勝敗・ショート候補）。</summary>
public sealed record StatsSummary(int Matches, int Sessions, int Wins, int Losses, int Unknown, int Unjudged, int ShortCandidates)
{
    /// <summary>勝率（判定不可・未判定を除く）。勝ち＋負けが 0 なら null（表示は「—」）。</summary>
    public double? WinRate => Wins + Losses == 0 ? null : (double)Wins / (Wins + Losses);
}

/// <summary>世界戦闘力の 1 点（試合日時と値）。</summary>
public readonly record struct GspPoint(DateTime PlayedAt, long Gsp);

/// <summary>期間の世界戦闘力の推移。点は描画用に間引き済み。最新値・増減は間引く前の値から出す。</summary>
public sealed record GspTrend(IReadOnlyList<GspPoint> Points, long? Latest, long? Change);

/// <summary>
/// キャラ別の成績（相手キャラ別・自分キャラ別）。<see cref="LatestGsp"/> は自分キャラ別だけに入る、期間内でそのキャラの最後の世界戦闘力。
/// </summary>
public sealed record FighterStat(string Name, int Matches, int Wins, int Losses, long? LatestGsp = null)
{
    /// <summary>最新の世界戦闘力の表示（無ければ「—」）。</summary>
    public string LatestGspText => LatestGsp is long gsp ? GspParsing.Format(gsp) : "—";

    /// <summary>勝率（勝ち＋負けが 0 なら null）。</summary>
    public double? WinRate => Wins + Losses == 0 ? null : (double)Wins / (Wins + Losses);
}

/// <summary>日ごとの成績。</summary>
public sealed record DailyStat(DateOnly Date, int Matches, int Wins, int Losses)
{
    /// <summary>勝率（勝ち＋負けが 0 なら null）。</summary>
    public double? WinRate => Wins + Losses == 0 ? null : (double)Wins / (Wins + Losses);
}

/// <summary>統計の計算のうち DB に依存しない部分（PRC-18。純粋ロジック）。</summary>
public static class StatsMath
{
    /// <summary>グラフの最大点数。</summary>
    public const int MaxTrendPoints = 200;

    /// <summary>期間の範囲を求める（今週は月曜 0 時始まり）。</summary>
    public static PeriodRange Range(StatsPeriod period, DateTime now)
    {
        var today = now.Date;
        return period switch
        {
            StatsPeriod.Today => new(today, today.AddDays(1)),
            StatsPeriod.ThisWeek => new(today.AddDays(-DaysSinceMonday(today)), today.AddDays(1)),
            StatsPeriod.ThisMonth => new(new DateTime(today.Year, today.Month, 1), today.AddDays(1)),
            StatsPeriod.Last30Days => new(now.AddDays(-30), null),
            _ => new(null, null),
        };
    }

    /// <summary>
    /// 点を最大 <paramref name="max"/> 個に間引く（最初と最後は必ず残し、その間は等間隔に選ぶ）。
    /// </summary>
    public static IReadOnlyList<T> Downsample<T>(IReadOnlyList<T> points, int max = MaxTrendPoints)
    {
        if (points.Count <= max || max < 2)
        {
            return points;
        }

        var result = new List<T>(max);
        for (var i = 0; i < max; i++)
        {
            var index = (int)Math.Round(i * (points.Count - 1) / (double)(max - 1), MidpointRounding.AwayFromZero);
            result.Add(points[index]);
        }

        return result;
    }

    private static int DaysSinceMonday(DateTime date) => ((int)date.DayOfWeek + 6) % 7;
}
