using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>音声無音検出（silencedetect 出力）の解析と、カット点（結合＋中点）算出の検証。</summary>
public class SilenceDetectionTests
{
    private const string Sample = """
        [silencedetect @ 0x1] silence_start: 10.0
        [silencedetect @ 0x1] silence_end: 11.0 | silence_duration: 1.0
        [silencedetect @ 0x1] silence_start: 20.5
        [silencedetect @ 0x1] silence_end: 20.9 | silence_duration: 0.4
        """;

    [Fact]
    public void Parse_pairs_start_and_end_in_order()
    {
        var s = SilenceDetection.Parse(Sample);

        Assert.Equal(2, s.Count);
        Assert.Equal(10.0, s[0].StartSec, 3);
        Assert.Equal(11.0, s[0].EndSec, 3);
        Assert.Equal(20.5, s[1].StartSec, 3);
        Assert.Equal(20.9, s[1].EndSec, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("no silence lines here")]
    public void Parse_returns_empty_when_absent(string? text)
    {
        Assert.Empty(SilenceDetection.Parse(text));
    }

    [Fact]
    public void Parse_drops_unpaired_trailing_start()
    {
        var text = "silence_start: 5.0\nsilence_end: 6.0\nsilence_start: 9.0"; // end 欠け
        var s = SilenceDetection.Parse(text);

        Assert.Single(s);
        Assert.Equal(5.0, s[0].StartSec, 3);
    }

    [Fact]
    public void ToCutPoints_uses_midpoint_of_each_silence()
    {
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10, 11), new SilenceInterval(20, 21)], mergeGapSeconds: 0.4);

        Assert.Equal(2, cuts.Count);
        Assert.Equal(10.5, cuts[0].TotalSeconds, 3);
        Assert.Equal(20.5, cuts[1].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_merges_nearby_intervals_into_one_cut()
    {
        // 間隔 0.2s (<0.4s) の 3 区間 → 1 つの切れ目に結合し、全体 [10.0,12.0] の中点 11.0
        var cuts = SilenceDetection.ToCutPoints(
        [
            new SilenceInterval(10.0, 10.5),
            new SilenceInterval(10.7, 11.2),
            new SilenceInterval(11.4, 12.0),
        ], mergeGapSeconds: 0.4);

        Assert.Single(cuts);
        Assert.Equal(11.0, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_keeps_far_intervals_separate()
    {
        // 間隔 0.5s (>0.4s) は結合しない
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10.0, 10.5), new SilenceInterval(11.0, 11.5)], mergeGapSeconds: 0.4);

        Assert.Equal(2, cuts.Count);
    }

    [Fact]
    public void ToCutPoints_sorts_unordered_input()
    {
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(20, 21), new SilenceInterval(10, 11)], mergeGapSeconds: 0.4);

        Assert.Equal(10.5, cuts[0].TotalSeconds, 3);
        Assert.Equal(20.5, cuts[1].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_empty_input_gives_no_cuts()
    {
        Assert.Empty(SilenceDetection.ToCutPoints([], mergeGapSeconds: 0.4));
    }

    [Fact]
    public void ToCutPoints_drops_silence_shorter_than_hold()
    {
        // スパン 0.2s (<0.5s) の短い無音は、足切り 0.5s では採用しない（待機→対戦の細切れ除外）
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10.0, 10.2)], mergeGapSeconds: 0.4, minContinuousSilenceSeconds: 0.5);

        Assert.Empty(cuts);
    }

    [Fact]
    public void ToCutPoints_keeps_silence_at_or_above_hold()
    {
        // 0.2s は落とし、0.6s は残す（足切り 0.5s）
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10.0, 10.2), new SilenceInterval(20.0, 20.6)],
            mergeGapSeconds: 0.4, minContinuousSilenceSeconds: 0.5);

        Assert.Single(cuts);
        Assert.Equal(20.3, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_hold_boundary_is_inclusive()
    {
        // スパンちょうど 0.5s は採用する（>= 判定）
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10.0, 10.5)], mergeGapSeconds: 0.4, minContinuousSilenceSeconds: 0.5);

        Assert.Single(cuts);
        Assert.Equal(10.25, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_hold_requires_continuous_silence_not_chained_short_ones()
    {
        // 各区間は 0.2s で、間に 0.3s の非無音（＝連続していない）。結合後スパンは 0.7s だが、
        // 「連続した無音」が下限 0.5s に満たないため採用しない（短い無音の連なりでは切らない）。
        var cuts = SilenceDetection.ToCutPoints(
        [
            new SilenceInterval(10.0, 10.2),
            new SilenceInterval(10.5, 10.7),
        ], mergeGapSeconds: 0.4, minContinuousSilenceSeconds: 0.5);

        Assert.Empty(cuts);
    }

    [Fact]
    public void ToCutPoints_merges_adjacent_survivors_into_one_cut()
    {
        // どちらも 0.6s ≥ 下限 0.5s で残り、間隔 0.3s (<0.4s) なので 1 つの切れ目に結合（全体 [10.0,11.5] の中点 10.75）。
        var cuts = SilenceDetection.ToCutPoints(
        [
            new SilenceInterval(10.0, 10.6),
            new SilenceInterval(10.9, 11.5),
        ], mergeGapSeconds: 0.4, minContinuousSilenceSeconds: 0.5);

        Assert.Single(cuts);
        Assert.Equal(10.75, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_default_hold_zero_keeps_short_silences()
    {
        // 既定（足切りなし＝0）では従来どおり短い無音も採用する（後方互換）
        var cuts = SilenceDetection.ToCutPoints(
            [new SilenceInterval(10.0, 10.1)], mergeGapSeconds: 0.4);

        Assert.Single(cuts);
    }

    [Theory]
    [InlineData(500, 60.0, 0.5)]      // 30 フレーム丁度
    [InlineData(510, 60.0, 31.0 / 60)] // 30.6 フレーム → 切り上げ 31
    [InlineData(90, 60.0, 0.1)]        // 5.4 フレーム → 切り上げ 6 = 0.1s
    [InlineData(1000, 30.0, 1.0)]      // 30 フレーム丁度（30fps）
    [InlineData(500, 0.0, 0.5)]        // fps 不明 → ミリ秒をそのまま秒に（フレーム整合なし）
    public void MsToFrameAlignedSeconds_ceils_to_nearest_frame(int holdMs, double fps, double expected)
    {
        Assert.Equal(expected, SilenceDetection.MsToFrameAlignedSeconds(holdMs, fps), 6);
    }

    [Theory]
    [InlineData(0, 60.0)]
    [InlineData(-10, 60.0)]
    public void MsToFrameAlignedSeconds_zero_or_negative_gives_no_hold(int holdMs, double fps)
    {
        Assert.Equal(0, SilenceDetection.MsToFrameAlignedSeconds(holdMs, fps));
    }
}
