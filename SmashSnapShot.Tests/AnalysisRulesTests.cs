using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>解析の分類・番号付け・キャラの割り当ての検証（TC-15c, PRC-03）。</summary>
public class AnalysisRulesTests
{
    [Fact]
    public void Classify_numbers_only_matches_in_time_order()
    {
        (double, double)[] segments = [(0, 15), (15, 200), (200, 210), (210, 230.5), (230.5, 231), (231, 400)];

        var classes = AnalysisRules.Classify(segments, battleMinSeconds: 20);

        Assert.Equal(
            [new(false, null), new(true, 1), new(false, null), new(true, 2), new(false, null), new(true, 3)],
            classes);
    }

    [Fact]
    public void Classify_boundary_is_strictly_longer_than_battle_min()
    {
        var classes = AnalysisRules.Classify([(0, 20), (20, 40.01)], battleMinSeconds: 20);

        Assert.Equal([new SegmentClass(false, null), new SegmentClass(true, 1)], classes);
    }

    [Theory]
    [InlineData("プリン", "マリオ", null, "プリン", "マリオ")]
    [InlineData(null, "マリオ", "プリン", "プリン", "マリオ")]
    [InlineData(" ", "マリオ", null, null, "マリオ")]
    [InlineData("ピカチュウ", null, "プリン", "ピカチュウ", null)]
    [InlineData(null, "", " ", null, null)]
    public void ResolveFighters_maps_1p_to_me_and_falls_back_to_default(string? left, string? right, string? defaultMy,
        string? expectedMy, string? expectedOpponent)
    {
        Assert.Equal((expectedMy, expectedOpponent), AnalysisRules.ResolveFighters(left, right, defaultMy));
    }
}
