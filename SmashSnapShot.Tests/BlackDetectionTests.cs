using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>映像の暗転検出（blackdetect 出力）の解析と、カット点（オフセット＋結合＋中点）算出の検証。</summary>
public class BlackDetectionTests
{
    private const string Sample = """
        [blackdetect @ 0x1] black_start:1 black_end:1.2 black_duration:0.2
        [blackdetect @ 0x1] black_start:5.5 black_end:5.8 black_duration:0.3
        """;

    [Fact]
    public void Parse_reads_start_and_end_pairs()
    {
        var b = BlackDetection.Parse(Sample);

        Assert.Equal(2, b.Count);
        Assert.Equal(1.0, b[0].StartSec, 3);
        Assert.Equal(1.2, b[0].EndSec, 3);
        Assert.Equal(5.5, b[1].StartSec, 3);
        Assert.Equal(5.8, b[1].EndSec, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("no black lines here")]
    public void Parse_returns_empty_when_absent(string? text)
    {
        Assert.Empty(BlackDetection.Parse(text));
    }

    [Fact]
    public void ToCutPoints_applies_offset_and_takes_midpoint()
    {
        // ウィンドウ先頭 100s の走査で相対 [1.0,1.2] を検出 → 絶対中点 100 + 1.1 = 101.1
        var cuts = BlackDetection.ToCutPoints(
            [new BlackInterval(1.0, 1.2)], offsetSec: 100, mergeGapSeconds: 0.2);

        Assert.Single(cuts);
        Assert.Equal(101.1, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_merges_nearby_black_into_one_cut()
    {
        // 間隔 0.1s (<0.2s) → 結合し全体 [1.0,1.3] の中点 1.15（オフセット0）
        var cuts = BlackDetection.ToCutPoints(
        [
            new BlackInterval(1.0, 1.1),
            new BlackInterval(1.2, 1.3),
        ], offsetSec: 0, mergeGapSeconds: 0.2);

        Assert.Single(cuts);
        Assert.Equal(1.15, cuts[0].TotalSeconds, 3);
    }

    [Fact]
    public void ToCutPoints_keeps_far_black_separate()
    {
        // 間隔 0.4s (>0.2s) は結合しない
        var cuts = BlackDetection.ToCutPoints(
            [new BlackInterval(1.0, 1.1), new BlackInterval(1.5, 1.6)], offsetSec: 0, mergeGapSeconds: 0.2);

        Assert.Equal(2, cuts.Count);
    }

    [Fact]
    public void ToCutPoints_empty_input_gives_no_cuts()
    {
        Assert.Empty(BlackDetection.ToCutPoints([], offsetSec: 10, mergeGapSeconds: 0.2));
    }
}
