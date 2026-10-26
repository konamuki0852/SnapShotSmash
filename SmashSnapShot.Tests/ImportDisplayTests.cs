using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>取り込み行の表示文言の検証（TC-01a）。</summary>
public class ImportDisplayTests
{
    [Theory]
    [InlineData(6130, "1:42:10")]
    [InlineData(2462, "0:41:02")]
    [InlineData(59.6, "0:01:00")]
    [InlineData(-3, "0:00:00")]
    public void Duration_is_hours_minutes_seconds(double seconds, string expected)
    {
        Assert.Equal(expected, ImportDisplay.Duration(seconds));
    }

    [Fact]
    public void Meta_joins_known_parts()
    {
        Assert.Equal("2.4 GB ・ 1:42:10", ImportDisplay.Meta(2_576_980_378, 6130));
        Assert.Equal("2.4 GB", ImportDisplay.Meta(2_576_980_378, null));
        Assert.Equal("", ImportDisplay.Meta(null, null));
    }

    [Fact]
    public void AnalysisSummary_shows_breakdown_and_unknown_only_when_present()
    {
        Assert.Equal("52 試合を検出（30 勝 21 敗 1 判定不可）", ImportDisplay.AnalysisSummary(52, 30, 21));
        Assert.Equal("4 試合を検出（2 勝 2 敗）", ImportDisplay.AnalysisSummary(4, 2, 2));
        Assert.StartsWith("試合が見つかりませんでした", ImportDisplay.AnalysisSummary(0, 0, 0));
    }

    [Fact]
    public void SavedSummary_counts_matches()
    {
        Assert.Equal("20 試合（12 勝 8 敗）", ImportDisplay.SavedSummary(20, 12, 8));
        Assert.Equal("3 試合（1 勝 0 敗 2 判定不可）", ImportDisplay.SavedSummary(3, 1, 0));
        Assert.Equal("52 試合", ImportDisplay.SavedSummary(52, 0, 0));
    }
}
