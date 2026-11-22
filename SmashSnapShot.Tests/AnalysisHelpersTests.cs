using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>検出プロファイル・差し込みの語・世界戦闘力の割り当て・タイムラインの計算の検証（TC-02a, TC-06c, TC-15b, TC-04a）。</summary>
public class AnalysisHelpersTests
{
    private static readonly DetectionParameters Custom = new(true, -80, 650, false, 60, 30, 25);

    // ---- DetectionProfiles（TC-02a） ----

    [Fact]
    public void Resolve_uses_fixed_values_except_custom_and_shares_battle_min()
    {
        Assert.Equal(new DetectionParameters(true, -72, 500, true, 40, 50, 25), DetectionProfiles.Resolve(DetectionProfile.Standard, Custom));
        Assert.Equal(new DetectionParameters(true, -72, 500, false, 40, 50, 25), DetectionProfiles.Resolve(DetectionProfile.SilenceOnly, Custom));
        Assert.Equal(new DetectionParameters(false, -72, 500, true, 40, 50, 25), DetectionProfiles.Resolve(DetectionProfile.BlackOnly, Custom));
        Assert.Equal(Custom, DetectionProfiles.Resolve(DetectionProfile.Custom, Custom));
    }

    [Fact]
    public void FromLegacySettings_keeps_tuned_values_as_custom()
    {
        Assert.Equal(DetectionProfile.Standard, DetectionProfiles.FromLegacySettings(DetectionProfiles.Defaults with { BattleMinSeconds = 30 }));
        Assert.Equal(DetectionProfile.Custom, DetectionProfiles.FromLegacySettings(DetectionProfiles.Defaults with { SilenceThresholdDb = -80 }));
        Assert.Equal(DetectionProfile.Custom, DetectionProfiles.FromLegacySettings(DetectionProfiles.Defaults with { BlackEnabled = false }));
    }

    [Theory]
    [InlineData(DetectionProfile.Standard, "standard")]
    [InlineData(DetectionProfile.SilenceOnly, "silence_only")]
    [InlineData(DetectionProfile.BlackOnly, "black_only")]
    [InlineData(DetectionProfile.Custom, "custom")]
    public void Profile_tokens_round_trip(DetectionProfile profile, string token)
    {
        Assert.Equal(token, DetectionProfiles.ToToken(profile));
        Assert.Equal(profile, DetectionProfiles.FromToken(token));
        Assert.Null(DetectionProfiles.FromToken("garbage"));
    }

    // ---- TokenResolver（TC-06c） ----

    [Fact]
    public void Resolve_replaces_tokens_with_match_values()
    {
        var values = new TokenValues("ダークサムス", "プリン", 16358470, MatchOutcome.Win, new DateTime(2026, 10, 10, 19, 58, 0), 52);

        Assert.Equal("ダークサムス戦", TokenResolver.Resolve("{相手キャラ}戦", values));
        Assert.Equal("世界戦闘力: 16,358,470", TokenResolver.Resolve("世界戦闘力: {世界戦闘力}", values));
        Assert.Equal(
            "【スマブラSP】プリン vs ダークサムス 勝利｜世界戦闘力 1635 万 #shorts",
            TokenResolver.Resolve("【スマブラSP】{自分キャラ} vs {相手キャラ} {勝敗}｜世界戦闘力 {世界戦闘力の万単位} 万 #shorts", values));
        Assert.Equal("2026/10/10 #052", TokenResolver.Resolve("{日付} #{番号}", values));
    }

    [Fact]
    public void Resolve_missing_values_become_empty_and_unknown_tokens_stay()
    {
        var values = new TokenValues(Outcome: MatchOutcome.Unknown);

        Assert.Equal("戦 /  / ", TokenResolver.Resolve("{相手キャラ}戦 / {世界戦闘力} / {勝敗}", values));
        Assert.Equal("{未知} と {相手 キャラ}", TokenResolver.Resolve("{未知} と {相手 キャラ}", values));
        Assert.Equal("敗北", TokenResolver.Resolve("{勝敗}", new TokenValues(Outcome: MatchOutcome.Lose)));
        Assert.Equal("", TokenResolver.Resolve(null, values));
    }

    // ---- GspTimeline（TC-15b） ----

    [Fact]
    public void Assign_gives_value_read_before_match_and_carries_it_for_same_fighter()
    {
        GspReading[] segments =
        [
            Screen(null),                 // キャラ選択（読めない）
            Match("プリン"),              // 試合 1 → まだ値が無い
            Screen(16000000),             // 読めた
            Match("プリン"),              // 試合 2 → 16000000
            Screen(null),                 // 読めない → 同じキャラの値を流用
            Match("プリン"),              // 試合 3 → 16000000
            Screen(16100000),
            Match("プリン"),              // 試合 4 → 16100000
        ];

        var assigned = GspTimeline.Assign(segments);

        Assert.Equal([null, null, null, 16000000, null, 16000000, null, 16100000], assigned.Select(v => v.Gsp));
    }

    [Fact]
    public void Assign_does_not_carry_another_fighters_value()
    {
        GspReading[] segments =
        [
            Screen(16000000),
            Match("プリン"),              // プリン 16000000
            Screen(null),                 // キャラを替えたが読めない
            Match("ピカチュウ"),          // ピカチュウ → プリンの値を入れず、ピカチュウの直近値（DB）
            Screen(null),
            Match("ネス"),                // ネス → 値が無いので空
            Screen(null),
            Match("プリン"),              // プリンに戻る → 録画の中のプリンの値
        ];

        var assigned = GspTimeline.Assign(segments, fighter => fighter == "ピカチュウ" ? 9000000 : null);

        Assert.Equal([16000000L, 9000000L, null, 16000000L], Matches(segments, assigned).Select(v => v.Gsp));
    }

    [Fact]
    public void Assign_uses_previous_value_of_same_fighter_until_first_reading()
    {
        GspReading[] segments =
        [
            Screen(null),                 // キャラ選択（読めない）
            Match("プリン"),              // 試合 1 → それまでのプリンの直近の値
            Screen(16000000),
            Match("プリン"),              // 試合 2 → 録画の中で読めた値
        ];
        var asked = new List<string>();

        var assigned = GspTimeline.Assign(segments, fighter =>
        {
            asked.Add(fighter);
            return 15900000;
        });

        Assert.Equal([15900000L, 16000000L], Matches(segments, assigned).Select(v => v.Gsp));
        Assert.Equal(["プリン"], asked); // 直近の値はキャラごとに 1 回だけ引く
    }

    [Fact]
    public void Assign_gives_unknown_fighter_only_value_read_right_before()
    {
        GspReading[] segments =
        [
            Screen(16000000),
            Match(null),                  // キャラ不明でも直前に読めた値は入る
            Screen(null),
            Match(null),                  // 流用しない（別キャラかもしれない）
        ];

        var assigned = GspTimeline.Assign(segments, _ => 15000000);

        Assert.Equal([16000000L, null], Matches(segments, assigned).Select(v => v.Gsp));
    }

    [Fact]
    public void Assign_carries_total_regardless_of_fighter()
    {
        GspReading[] segments =
        [
            Screen(null, total: null),
            Match("プリン"),              // 録画より前の直近の総合
            Screen(16000000, total: 11800000),
            Match("プリン"),
            Screen(null, total: null),    // 読めない → 前の総合を流用（キャラを替えても）
            Match("ピカチュウ"),
            Screen(null, total: 11900000),
            Match("ピカチュウ"),
        ];

        var assigned = GspTimeline.Assign(segments, previousTotal: 11700000);

        Assert.Equal([11700000L, 11800000L, 11800000L, 11900000L], Matches(segments, assigned).Select(v => v.Total));
        Assert.Equal([null, 16000000L, null, null], Matches(segments, assigned).Select(v => v.Gsp));
    }

    private static GspReading Screen(long? gsp, long? total = null) => new(false, new GspValues(gsp, total));

    private static GspReading Match(string? myFighter) => new(true, MyFighter: myFighter);

    private static IEnumerable<GspValues> Matches(GspReading[] segments, GspValues[] assigned) =>
        assigned.Where((_, i) => segments[i].IsMatch);

    // ---- TimelineLayout（TC-04a） ----

    [Fact]
    public void Place_is_proportional_to_time_within_view()
    {
        Assert.Equal(new TimelineSpan(0.1, 0.2), Round(TimelineLayout.Place(10, 30, 0, 100)));
        Assert.Equal(new TimelineSpan(0.0, 0.1), Round(TimelineLayout.Place(-50, 10, 0, 100)));  // 左にはみ出た分は切る
        Assert.Equal(new TimelineSpan(0.9, 0.1), Round(TimelineLayout.Place(90, 150, 0, 100)));  // 右にはみ出た分は切る
        Assert.Equal(new TimelineSpan(0.5, TimelineLayout.MinWidth), TimelineLayout.Place(50, 50.01, 0, 100)); // 極小は最小幅
        Assert.Equal(0, TimelineLayout.Place(120, 150, 0, 100).Width);                           // 範囲外は見えない
        Assert.Equal(new TimelineSpan(0.25, 0.25), Round(TimelineLayout.Place(150, 200, 100, 300))); // ズームした範囲
    }

    [Theory]
    [InlineData(60, 10)]
    [InlineData(150, 30)]
    [InlineData(25 * 60, 300)]
    [InlineData(3 * 3600 + 12 * 60, 1800)]
    [InlineData(30 * 3600, 7200)]
    public void TickInterval_keeps_ten_or_fewer_ticks(double viewSec, double expected)
    {
        Assert.Equal(expected, TimelineLayout.TickInterval(viewSec));
    }

    [Fact]
    public void Ticks_are_multiples_of_interval_and_labels_switch_to_hours()
    {
        Assert.Equal([0.0, 60, 120], TimelineLayout.Ticks(0, 150, 60));
        Assert.Equal([1800.0, 3600], TimelineLayout.Ticks(1000, 3700, 1800));
        Assert.Equal("2:30", TimelineLayout.FormatTick(150, 600));
        Assert.Equal("1:30", TimelineLayout.FormatTick(5400, 3 * 3600));
        Assert.Equal("0:00", TimelineLayout.FormatTick(0, 3 * 3600));
    }

    private static TimelineSpan Round(TimelineSpan span) => new(Math.Round(span.Left, 6), Math.Round(span.Width, 6));
}
