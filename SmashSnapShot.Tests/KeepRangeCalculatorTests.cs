using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Tests;

public class KeepRangeCalculatorTests
{
    [Fact]
    public void EffectiveBounds_TrimEndZero_MeansEnd()
    {
        var (lo, hi) = KeepRangeCalculator.EffectiveBounds(100, 5, 0);
        Assert.Equal(5, lo);
        Assert.Equal(100, hi);
    }

    [Fact]
    public void EffectiveBounds_ReversedTrim_IsNormalized()
    {
        var (lo, hi) = KeepRangeCalculator.EffectiveBounds(100, 80, 20);
        Assert.Equal(20, lo);
        Assert.Equal(80, hi);
    }

    [Fact]
    public void EffectiveBounds_NonPositiveTotal_IsZeroRange()
    {
        var (lo, hi) = KeepRangeCalculator.EffectiveBounds(0, 5, 50);
        Assert.Equal(0, lo);
        Assert.Equal(0, hi);
    }

    [Fact]
    public void EffectiveBounds_TrimStartBeyondTotal_ClampedToTotal()
    {
        var (lo, hi) = KeepRangeCalculator.EffectiveBounds(100, 150, 0);
        Assert.Equal(100, lo);
        Assert.Equal(100, hi);
    }

    [Fact]
    public void EffectiveBounds_NegativeTrimStart_ClampedToZero()
    {
        var (lo, hi) = KeepRangeCalculator.EffectiveBounds(100, -10, 50);
        Assert.Equal(0, lo);
        Assert.Equal(50, hi);
    }

    [Fact]
    public void Compute_NoRemoves_KeepsWholeTrimmedRange()
    {
        var keep = KeepRangeCalculator.Compute(100, 10, 90, Array.Empty<(double, double)>());
        Assert.Single(keep);
        Assert.Equal((10.0, 90.0), keep[0]);
    }

    [Fact]
    public void Compute_SingleRemove_SplitsIntoTwo()
    {
        var keep = KeepRangeCalculator.Compute(100, 0, 100, new[] { (40.0, 60.0) });
        Assert.Equal(2, keep.Count);
        Assert.Equal((0.0, 40.0), keep[0]);
        Assert.Equal((60.0, 100.0), keep[1]);
    }

    [Fact]
    public void Compute_OverlappingRemoves_AreMerged()
    {
        var keep = KeepRangeCalculator.Compute(100, 0, 100, new[] { (20.0, 50.0), (40.0, 70.0) });
        Assert.Equal(2, keep.Count);
        Assert.Equal((0.0, 20.0), keep[0]);
        Assert.Equal((70.0, 100.0), keep[1]);
    }

    [Fact]
    public void Compute_RemovesOutsideBounds_AreClampedAway()
    {
        var keep = KeepRangeCalculator.Compute(100, 10, 90, new[] { (0.0, 5.0), (95.0, 100.0) });
        Assert.Single(keep);
        Assert.Equal((10.0, 90.0), keep[0]);
    }

    [Fact]
    public void Compute_ReversedRemove_IsNormalized()
    {
        var keep = KeepRangeCalculator.Compute(100, 0, 100, new[] { (60.0, 40.0) }); // start>end
        Assert.Equal(2, keep.Count);
        Assert.Equal((0.0, 40.0), keep[0]);
        Assert.Equal((60.0, 100.0), keep[1]);
    }
}
