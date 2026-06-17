using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Tests;

public class BgmRangeTests
{
    [Fact]
    public void ClampIn_WithinRange_Unchanged()
        => Assert.Equal(5.0, BgmRange.ClampIn(5, 60), 6);

    [Fact]
    public void ClampIn_TooCloseToOut_PulledBackByMinGap()
        => Assert.Equal(60 - BgmRange.MinGap, BgmRange.ClampIn(60, 60), 6);

    [Fact]
    public void ClampIn_BeyondOut_PulledBackByMinGap()
        => Assert.Equal(60 - BgmRange.MinGap, BgmRange.ClampIn(100, 60), 6);

    [Fact]
    public void ClampIn_OutUnknown_NotClamped()
        => Assert.Equal(5.0, BgmRange.ClampIn(5, 0), 6); // OUT=0（未確定）のときは触らない

    [Fact]
    public void ClampOut_WithinRange_Unchanged()
        => Assert.Equal(60.0, BgmRange.ClampOut(60, 1), 6);

    [Fact]
    public void ClampOut_TooCloseToIn_PushedForwardByMinGap()
        => Assert.Equal(1 + BgmRange.MinGap, BgmRange.ClampOut(1.05, 1), 6);
}
