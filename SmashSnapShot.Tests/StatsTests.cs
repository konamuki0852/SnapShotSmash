using System.Diagnostics;
using System.Globalization;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>戦績統計の検証（TC-17a〜c）。</summary>
public sealed class StatsTests : IDisposable
{
    private static readonly DateTime Day1 = new(2026, 10, 10, 17, 0, 0);
    private static readonly DateTime Day2 = new(2026, 10, 12, 21, 0, 0);

    private readonly LibraryDb _db = LibraryDb.OpenInMemory();
    private readonly MatchRepository _matches;
    private readonly StatsQuery _stats;

    public StatsTests()
    {
        _matches = new MatchRepository(_db);
        _stats = new StatsQuery(_db);
    }

    public void Dispose() => _db.Dispose();

    // ---- 期間（TC-17a） ----

    [Theory]
    [InlineData("2026-10-28 15:00", "2026-10-26", "2026-10-29")] // 水曜
    [InlineData("2026-11-01 23:59", "2026-10-26", "2026-11-02")] // 日曜は前の月曜から
    [InlineData("2026-10-26 00:00", "2026-10-26", "2026-10-27")] // 月曜 0 時
    public void Range_this_week_starts_on_monday(string now, string from, string to)
    {
        var range = StatsMath.Range(StatsPeriod.ThisWeek, Parse(now));

        Assert.Equal(new PeriodRange(Parse(from), Parse(to)), range);
    }

    [Fact]
    public void Range_today_month_last30_and_all()
    {
        var now = Parse("2026-10-28 15:30");

        Assert.Equal(new PeriodRange(Parse("2026-10-28"), Parse("2026-10-29")), StatsMath.Range(StatsPeriod.Today, now));
        Assert.Equal(new PeriodRange(Parse("2026-10-01"), Parse("2026-10-29")), StatsMath.Range(StatsPeriod.ThisMonth, now));
        Assert.Equal(new PeriodRange(Parse("2026-09-28 15:30"), null), StatsMath.Range(StatsPeriod.Last30Days, now));
        Assert.Equal(new PeriodRange(null, null), StatsMath.Range(StatsPeriod.All, now));
    }

    [Fact]
    public void Downsample_keeps_first_and_last_and_limits_count()
    {
        var points = Enumerable.Range(0, 1000).ToList();

        var sampled = StatsMath.Downsample(points, 200);

        Assert.Equal(200, sampled.Count);
        Assert.Equal(0, sampled[0]);
        Assert.Equal(999, sampled[^1]);
        Assert.Equal(sampled.OrderBy(x => x), sampled);
        Assert.Same(points, StatsMath.Downsample(points, 1000));
    }

    // ---- 集計値（TC-17b） ----

    [Fact]
    public void Summary_counts_outcomes_sessions_and_short_candidates()
    {
        Seed();

        var all = _stats.Summary(new PeriodRange(null, null));

        Assert.Equal(new StatsSummary(Matches: 6, Sessions: 2, Wins: 3, Losses: 1, Unknown: 1, Unjudged: 1, ShortCandidates: 2), all);
        Assert.Equal(0.75, all.WinRate);
    }

    [Fact]
    public void Summary_respects_period_and_win_rate_is_null_without_decided_matches()
    {
        Seed();

        var day2 = _stats.Summary(new PeriodRange(Day2.Date, Day2.Date.AddDays(1)));

        Assert.Equal(2, day2.Matches);
        Assert.Null(day2.WinRate);
    }

    [Fact]
    public void Trend_reports_latest_and_change_in_play_order()
    {
        Seed();

        var trend = _stats.Trend(new PeriodRange(null, null), "プリン");

        Assert.Equal([16000000L, 16100000L, 15900000L, 16200000L], trend.Points.Select(p => p.Gsp));
        Assert.Equal(16200000, trend.Latest);
        Assert.Equal(200000, trend.Change);
        Assert.Equal(new GspTrend([], null, null).Points, _stats.Trend(new PeriodRange(Day2.AddYears(1), null), "プリン").Points);
        Assert.Empty(_stats.Trend(new PeriodRange(null, null), null).Points);
    }

    [Fact]
    public void Trend_is_per_fighter_and_total_trend_spans_all_fighters()
    {
        var rec = new RecordingEntry(@"G:\OBS\c.mp4", "c", Day1, RecordingDateSource.CreationTime);
        Save(rec, 1, Day1, MatchOutcome.Win, 16000000, "プリン", "マリオ", total: 11800000);
        Save(rec, 2, Day1.AddMinutes(5), MatchOutcome.Win, 9000000, "ピカチュウ", "マリオ", total: 11810000);
        Save(rec, 3, Day1.AddMinutes(10), MatchOutcome.Lose, 16050000, "プリン", "マリオ", total: 11790000);
        Save(rec, 4, Day1.AddMinutes(15), MatchOutcome.Lose, null, "ネス", "マリオ");
        var all = new PeriodRange(null, null);

        Assert.Equal([16000000L, 16050000L], _stats.Trend(all, "プリン").Points.Select(p => p.Gsp)); // ピカチュウの値が混ざらない
        Assert.Equal(50000, _stats.Trend(all, "プリン").Change);
        Assert.Equal([9000000L], _stats.Trend(all, "ピカチュウ").Points.Select(p => p.Gsp));
        Assert.Equal(["プリン", "ピカチュウ"], _stats.GspFighters(all)); // 世界戦闘力の分かるキャラだけ、直近に使った順
        Assert.Equal(["ピカチュウ"], _stats.GspFighters(new PeriodRange(Day1.AddMinutes(1), Day1.AddMinutes(6))));
        Assert.Equal(["ネス", "プリン", "ピカチュウ"], _stats.MyFighters()); // 推移を見るキャラの候補: 世界戦闘力の無いキャラも含め、期間によらず直近に使った順

        var total = _stats.TotalTrend(all);
        Assert.Equal([11800000L, 11810000L, 11790000L], total.Points.Select(p => p.Gsp));
        Assert.Equal((11790000L, -10000L), (total.Latest!.Value, total.Change!.Value));

        Assert.Equal(
            [new FighterStat("プリン", 2, 1, 1, 16050000), new FighterStat("ネス", 1, 0, 1), new FighterStat("ピカチュウ", 1, 1, 0, 9000000)],
            _stats.ByMyFighter(all));
        Assert.Equal("16,050,000", _stats.ByMyFighter(all)[0].LatestGspText);
        Assert.Equal("—", _stats.ByMyFighter(all)[1].LatestGspText);
    }

    [Fact]
    public void ByOpponent_groups_unknown_and_orders_by_count()
    {
        Seed();

        var stats = _stats.ByOpponent(new PeriodRange(null, null));

        Assert.Equal(
            [new FighterStat("マリオ", 3, 2, 1), new FighterStat("カービィ", 1, 1, 0), new FighterStat("ゼルダ", 1, 0, 0), new FighterStat(StatsQuery.UnknownFighterLabel, 1, 0, 0)],
            stats);
        Assert.Equal(2.0 / 3, stats[0].WinRate);
        Assert.Null(stats[2].WinRate);
    }

    [Fact]
    public void ByMyFighter_and_Daily()
    {
        Seed();

        Assert.Equal([new FighterStat("プリン", 5, 3, 1, 16200000), new FighterStat("ピカチュウ", 1, 0, 0)], _stats.ByMyFighter(new PeriodRange(null, null)));
        Assert.Equal(
            [new DailyStat(DateOnly.FromDateTime(Day1), 4, 3, 1), new DailyStat(DateOnly.FromDateTime(Day2), 2, 0, 0)],
            _stats.Daily(new PeriodRange(null, null)));
    }

    // ---- 性能（TC-17c・NFR-11） ----

    [Fact]
    public void Ten_thousand_matches_filter_sort_and_stats_within_one_second()
    {
        SeedBulk(10_000);
        var all = new PeriodRange(null, null);
        var operations = new (string Name, Action Run)[]
        {
            ("一覧（既定）", () => _matches.List(new MatchQuery())),
            ("一覧（絞り込み＋検索＋世界戦闘力順）", () => _matches.List(new MatchQuery
            {
                Outcome = OutcomeFilter.Win, Opponents = ["マリオ", "クッパ"], Search = "マ", Sort = MatchSort.GspHighFirst,
            })),
            ("概要", () => _stats.Summary(all)),
            ("推移を見るキャラ", () => _stats.GspFighters(all)),
            ("推移を見るキャラの候補", () => _stats.MyFighters()),
            ("推移", () => _stats.Trend(all, "マリオ")),
            ("総合の推移", () => _stats.TotalTrend(all)),
            ("自分キャラ別", () => _stats.ByMyFighter(all)),
            ("相手キャラ別", () => _stats.ByOpponent(all)),
            ("日ごと", () => _stats.Daily(all)),
        };

        foreach (var (name, run) in operations)
        {
            run(); // 初回のコンパイル・キャッシュを除く
            for (var i = 0; i < 10; i++)
            {
                var watch = Stopwatch.StartNew();
                run();
                Assert.True(watch.ElapsedMilliseconds < 1000, $"{name} が {watch.ElapsedMilliseconds} ms かかった");
            }
        }

        Assert.Equal(10_000, _stats.Summary(all).Matches);
    }

    private void Seed()
    {
        var recA = new RecordingEntry(@"G:\OBS\a.mp4", "a", Day1, RecordingDateSource.CreationTime);
        var recB = new RecordingEntry(@"G:\OBS\b.mp4", "b", Day2, RecordingDateSource.CreationTime);
        Save(recA, 1, Day1, MatchOutcome.Win, 16000000, "プリン", "マリオ", shorted: true);
        Save(recA, 2, Day1.AddMinutes(5), MatchOutcome.Win, 16100000, "プリン", "マリオ");
        Save(recA, 3, Day1.AddMinutes(10), MatchOutcome.Lose, 15900000, "プリン", "マリオ");
        Save(recA, 4, Day1.AddMinutes(15), MatchOutcome.Win, 16200000, "プリン", "カービィ");
        Save(recB, 1, Day2, MatchOutcome.Unknown, null, "プリン", "ゼルダ");
        Save(recB, 2, Day2.AddMinutes(5), null, null, "ピカチュウ", null);
    }

    private void Save(RecordingEntry recording, int no, DateTime playedAt, MatchOutcome? outcome, long? gsp, string? me, string? opponent,
        bool shorted = false, long? total = null)
    {
        var info = new MatchInfo(outcome, InfoSource.Auto, gsp, InfoSource.Auto, me, opponent, InfoSource.Auto, total);
        _matches.SaveMatch(recording, new MatchEntry(no, null, null, 180, playedAt, $@"C:\o\{recording.Name}_{no:000}.mp4", null, info, shorted));
    }

    private void SeedBulk(int count)
    {
        string[] fighters = ["マリオ", "クッパ", "カービィ", "ゼルダ", "リンク", "ピカチュウ", "サムス", "ネス"];
        string[] outcomes = ["win", "lose", "unknown"];
        using var connection = _db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var recording = connection.CreateCommand())
        {
            recording.Transaction = transaction;
            recording.CommandText = "INSERT INTO recordings (id, name, recorded_at, recorded_at_source) VALUES (1, 'bulk', '2026-01-01T00:00:00', 'file_name');";
            recording.ExecuteNonQuery();
        }

        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO matches (recording_id, match_no, played_at, clip_path, outcome, gsp, my_fighter, opponent_fighter, shorted)
            VALUES (1, $no, $played, $clip, $outcome, $gsp, 'プリン', $opponent, $shorted);
            """;
        var no = insert.Parameters.Add("$no", Microsoft.Data.Sqlite.SqliteType.Integer);
        var played = insert.Parameters.Add("$played", Microsoft.Data.Sqlite.SqliteType.Text);
        var clip = insert.Parameters.Add("$clip", Microsoft.Data.Sqlite.SqliteType.Text);
        var outcome = insert.Parameters.Add("$outcome", Microsoft.Data.Sqlite.SqliteType.Text);
        var gsp = insert.Parameters.Add("$gsp", Microsoft.Data.Sqlite.SqliteType.Integer);
        var opponent = insert.Parameters.Add("$opponent", Microsoft.Data.Sqlite.SqliteType.Text);
        var shorted = insert.Parameters.Add("$shorted", Microsoft.Data.Sqlite.SqliteType.Integer);
        var start = new DateTime(2026, 1, 1, 18, 0, 0);
        for (var i = 1; i <= count; i++)
        {
            no.Value = i;
            played.Value = start.AddMinutes(i * 4).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            clip.Value = $@"C:\bulk\m_{i:00000}.mp4";
            outcome.Value = outcomes[i % 3];
            gsp.Value = i % 5 == 0 ? DBNull.Value : 15_000_000 + (i * 97 % 1_000_000);
            opponent.Value = fighters[i % fighters.Length];
            shorted.Value = i % 7 == 0 ? 1 : 0;
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static DateTime Parse(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture);
}
