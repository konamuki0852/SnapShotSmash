using System.Globalization;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Data;

/// <summary>
/// 戦績統計の集計（PRC-18・REQ-20）。統計は期間だけに従い、勝敗・相手キャラ等の絞り込みには従わない。
/// 期間は試合日時（played_at）の [from, to)。
/// </summary>
public sealed class StatsQuery(LibraryDb db)
{
    /// <summary>キャラが判定されていない試合をまとめる名前。</summary>
    public const string UnknownFighterLabel = "不明";

    private const string PeriodWhere = "($from IS NULL OR played_at >= $from) AND ($to IS NULL OR played_at < $to)";

    /// <summary>期間の概要。</summary>
    public StatsSummary Summary(PeriodRange period)
    {
        using var connection = db.OpenConnection();
        using var command = Command(connection, period, """
            SELECT COUNT(*), COUNT(DISTINCT recording_id),
                   COALESCE(SUM(outcome = 'win'), 0), COALESCE(SUM(outcome = 'lose'), 0),
                   COALESCE(SUM(outcome = 'unknown'), 0), COALESCE(SUM(outcome IS NULL), 0),
                   COALESCE(SUM(outcome = 'win' AND shorted = 0), 0)
            FROM matches WHERE
            """ + " " + PeriodWhere + ";");
        using var reader = command.ExecuteReader();
        reader.Read();
        return new StatsSummary(
            reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
            reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6));
    }

    /// <summary>世界戦闘力の推移（試合順。点は最大 200 に間引く）。</summary>
    public GspTrend Trend(PeriodRange period)
    {
        using var connection = db.OpenConnection();
        using var command = Command(connection, period,
            "SELECT played_at, gsp FROM matches WHERE gsp IS NOT NULL AND " + PeriodWhere + " ORDER BY played_at, id;");
        using var reader = command.ExecuteReader();
        var points = new List<GspPoint>();
        while (reader.Read())
        {
            points.Add(new GspPoint(DbValues.ParseTime(reader.GetString(0)), reader.GetInt64(1)));
        }

        if (points.Count == 0)
        {
            return new GspTrend([], null, null);
        }

        return new GspTrend(StatsMath.Downsample(points), points[^1].Gsp, points[^1].Gsp - points[0].Gsp);
    }

    /// <summary>相手キャラ別の成績（試合数の多い順）。</summary>
    public IReadOnlyList<FighterStat> ByOpponent(PeriodRange period) =>
        ByFighter(period, """
            SELECT opponent_fighter, COUNT(*), COALESCE(SUM(outcome = 'win'), 0), COALESCE(SUM(outcome = 'lose'), 0)
            FROM matches WHERE
            """ + " " + PeriodWhere + """

            GROUP BY opponent_fighter ORDER BY COUNT(*) DESC, opponent_fighter IS NULL, opponent_fighter;
            """);

    /// <summary>自分キャラ別の成績（試合数の多い順）。</summary>
    public IReadOnlyList<FighterStat> ByMyFighter(PeriodRange period) =>
        ByFighter(period, """
            SELECT my_fighter, COUNT(*), COALESCE(SUM(outcome = 'win'), 0), COALESCE(SUM(outcome = 'lose'), 0)
            FROM matches WHERE
            """ + " " + PeriodWhere + """

            GROUP BY my_fighter ORDER BY COUNT(*) DESC, my_fighter IS NULL, my_fighter;
            """);

    /// <summary>日ごとの成績（古い日から）。</summary>
    public IReadOnlyList<DailyStat> Daily(PeriodRange period)
    {
        using var connection = db.OpenConnection();
        using var command = Command(connection, period, """
            SELECT substr(played_at, 1, 10), COUNT(*), COALESCE(SUM(outcome = 'win'), 0), COALESCE(SUM(outcome = 'lose'), 0)
            FROM matches WHERE
            """ + " " + PeriodWhere + """

            GROUP BY substr(played_at, 1, 10) ORDER BY 1;
            """);
        using var reader = command.ExecuteReader();
        var days = new List<DailyStat>();
        while (reader.Read())
        {
            days.Add(new DailyStat(
                DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)));
        }

        return days;
    }

    private List<FighterStat> ByFighter(PeriodRange period, string sql)
    {
        using var connection = db.OpenConnection();
        using var command = Command(connection, period, sql);
        using var reader = command.ExecuteReader();
        var stats = new List<FighterStat>();
        while (reader.Read())
        {
            stats.Add(new FighterStat(
                DbValues.NullableString(reader, 0) ?? UnknownFighterLabel,
                reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)));
        }

        return stats;
    }

    private static SqliteCommand Command(SqliteConnection connection, PeriodRange period, string sql)
    {
        var command = connection.CreateCommand();
#pragma warning disable CA2100 // 定数の断片だけを連結した SQL（値はすべてパラメータ）
        command.CommandText = sql;
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$from", DbValues.TimeOrNull(period.From));
        command.Parameters.AddWithValue("$to", DbValues.TimeOrNull(period.To));
        return command;
    }
}
