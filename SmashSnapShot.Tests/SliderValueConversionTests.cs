using SmashSnapShot.Wpf.Controls;

namespace SmashSnapShot.Tests;

public class SliderValueConversionTests
{
    [Theory]
    [InlineData(0.6, true, "60")]   // 倍率0.6 → 60%
    [InlineData(1.0, true, "100")]
    [InlineData(30, false, "30")]
    [InlineData(29.6, false, "30")] // 整数丸め
    public void ToDisplay(double value, bool isPercent, string expected)
        => Assert.Equal(expected, SliderValueConversion.ToDisplay(value, isPercent));

    [Theory]
    [InlineData("60", true, 0.0, 1.5, 0.6)]
    [InlineData("200", true, 0.0, 1.5, 1.5)]  // 上限クランプ
    [InlineData("45", false, 0, 100, 45.0)]
    [InlineData("-5", false, 0, 100, 0.0)]     // 下限クランプ
    public void TryParseToValue_Valid_ClampsToRange(
        string text, bool isPercent, double min, double max, double expected)
    {
        var v = SliderValueConversion.TryParseToValue(text, isPercent, min, max);
        Assert.NotNull(v);
        Assert.Equal(expected, v!.Value, 6); // 浮動小数のため6桁精度で比較
    }

    [Fact]
    public void TryParseToValue_Invalid_ReturnsNull()
        => Assert.Null(SliderValueConversion.TryParseToValue("abc", false, 0, 100));
}
