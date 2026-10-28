using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>試合ライブラリの表示文言と行の組み立ての検証（TC-16h）。</summary>
public class LibraryDisplayTests
{
    private static readonly DateTime Recorded = new(2026, 10, 10, 17, 17, 41);

    [Fact]
    public void RecordingHeader_shows_date_weekday_and_time()
    {
        Assert.Equal("10/10（土）17:17 の録画", LibraryDisplay.RecordingHeader(Recorded));
    }

    [Fact]
    public void GroupSummary_counts_outcomes_and_shows_first_and_last_gsp()
    {
        var matches = new[]
        {
            Match(1, 1, MatchOutcome.Win, 16_364_020),
            Match(2, 1, MatchOutcome.Lose, null),
            Match(3, 1, MatchOutcome.Unknown, 16_358_470),
        };

        Assert.Equal("3 試合 ・ 1 勝 1 敗 1 判定不可 ・ 世界戦闘力 16,364,020 → 16,358,470", LibraryDisplay.GroupSummary(matches));
        Assert.Equal("1 試合 ・ 1 勝 0 敗", LibraryDisplay.GroupSummary([Match(1, 1, MatchOutcome.Win, null)]));
    }

    [Fact]
    public void BuildRows_chunks_cards_and_inserts_headers_when_grouped()
    {
        var cards = Enumerable.Range(1, 6).Select(i => new LibraryMatchViewModel(Match(i, i <= 5 ? 1 : 2, MatchOutcome.Win, null), false)).ToList();

        var grouped = LibraryDisplay.BuildRows(cards, group: true, columns: 4);
        Assert.Collection(grouped,
            r => Assert.IsType<LibraryHeaderRow>(r),
            r => Assert.Equal(4, Assert.IsType<LibraryCardRow>(r).Cards.Count),
            r => Assert.Single(Assert.IsType<LibraryCardRow>(r).Cards),
            r => Assert.IsType<LibraryHeaderRow>(r),
            r => Assert.Single(Assert.IsType<LibraryCardRow>(r).Cards));

        var flat = LibraryDisplay.BuildRows(cards, group: false, columns: 4);
        Assert.Equal(2, flat.Count);
        Assert.All(flat, r => Assert.IsType<LibraryCardRow>(r));
    }

    [Theory]
    [InlineData(42100L, "▲ 42,100")]
    [InlineData(-1200L, "▼ 1,200")]
    [InlineData(0L, "± 0")]
    [InlineData(null, "")]
    public void GspChange_shows_direction(long? change, string expected)
    {
        Assert.Equal(expected, LibraryDisplay.GspChange(change));
    }

    [Theory]
    [InlineData(0.583, "58%")]
    [InlineData(null, "—")]
    public void WinRate_is_a_rounded_percentage(double? rate, string expected)
    {
        Assert.Equal(expected, LibraryDisplay.WinRate(rate));
    }

    private static MatchRecord Match(int no, long recordingId, MatchOutcome outcome, long? gsp) => new(
        no, recordingId, "rec", @"C:\rec.mp4", Recorded, no, no * 300, (no * 300) + 180, 180, Recorded.AddSeconds(no * 300),
        $@"C:\clips\{no}.mp4", null, new MatchInfo(outcome, InfoSource.Auto, gsp), false, Recorded);
}
