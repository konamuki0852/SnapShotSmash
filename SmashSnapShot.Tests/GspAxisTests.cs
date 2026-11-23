using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>世界戦闘力の推移グラフの軸（TC-17b。SCR-16-I15）。</summary>
public sealed class GspAxisTests
{
    private static readonly DateTime Day1 = new(2026, 11, 3, 21, 4, 0);
    private static readonly DateTime Day2 = new(2026, 11, 22, 20, 30, 0);

    [Fact]
    public void Axis_widens_min_and_max_by_a_tenth_and_rounds_to_a_nice_step()
    {
        var axis = GspAxis.For([new(Day1, 16_000_000), new(Day1.AddMinutes(5), 16_050_000), new(Day2, 16_020_000)])!;

        // 幅 50,000 の 1 割（5,000）だけ上下に広げ、刻み 20,000 に丸める
        Assert.Equal((15_980_000d, 16_060_000d), (axis.Bottom, axis.Top));
        Assert.Equal(("15,980,000", "16,060,000"), (axis.BottomText, axis.TopText));
        Assert.Equal(("2026/11/3", "2026/11/22"), (axis.StartText, axis.EndText)); // 時刻は出さない
    }

    [Fact]
    public void Flat_values_still_get_room_above_and_below()
    {
        var axis = GspAxis.For([new(Day1, 16_000_000), new(Day2, 16_000_000)])!;

        Assert.True(axis.Bottom < 16_000_000 && axis.Top > 16_000_000);
    }

    [Theory]
    [InlineData(new long[] { 9_000_000, 9_000_120 })]
    [InlineData(new long[] { 12_953_057, 12_990_147, 12_987_041 })]
    [InlineData(new long[] { 1_000_000, 99_999_999 })]
    public void Points_never_touch_the_edges(long[] values)
    {
        var axis = GspAxis.For([.. values.Select((v, i) => new GspPoint(Day1.AddMinutes(i), v))])!;

        Assert.True(axis.Bottom < values.Min() && axis.Top > values.Max());
    }

    [Fact]
    public void No_axis_for_fewer_than_two_points()
    {
        Assert.Null(GspAxis.For([]));
        Assert.Null(GspAxis.For([new(Day1, 16_000_000)]));
    }

    [Theory]
    [InlineData(0.7, 1)]
    [InlineData(1.5, 2)]
    [InlineData(3, 5)]
    [InlineData(7, 10)]
    [InlineData(15_000, 20_000)]
    public void NiceStep_rounds_up_to_1_2_5_times_a_power_of_ten(double rough, double expected)
    {
        Assert.Equal(expected, GspAxis.NiceStep(rough), 6);
    }
}
