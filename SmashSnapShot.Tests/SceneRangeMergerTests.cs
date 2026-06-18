using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

public class SceneRangeMergerTests
{
    [Fact]
    public void Merge_NonContiguous_KeptSeparate()
    {
        // 対戦1[10,30] と 対戦2[40,60]（間のメニューは非選択＝除外）→ 2本のまま
        var r = SceneRangeMerger.Merge(new[] { (10.0, 30.0), (40.0, 60.0) });
        Assert.Equal(2, r.Count);
        Assert.Equal((10.0, 30.0), r[0]);
        Assert.Equal((40.0, 60.0), r[1]);
    }

    [Fact]
    public void Merge_Contiguous_Merged()
    {
        // 連続選択 [10,30][30,55] → [10,55] 1本に統合
        var r = SceneRangeMerger.Merge(new[] { (10.0, 30.0), (30.0, 55.0) });
        Assert.Single(r);
        Assert.Equal((10.0, 55.0), r[0]);
    }

    [Fact]
    public void Merge_Unordered_SortedThenMerged()
    {
        var r = SceneRangeMerger.Merge(new[] { (30.0, 55.0), (10.0, 30.0) });
        Assert.Single(r);
        Assert.Equal((10.0, 55.0), r[0]);
    }

    [Fact]
    public void Merge_Overlapping_Merged()
    {
        var r = SceneRangeMerger.Merge(new[] { (10.0, 40.0), (30.0, 60.0) });
        Assert.Single(r);
        Assert.Equal((10.0, 60.0), r[0]);
    }

    [Fact]
    public void Merge_Empty_ReturnsEmpty()
        => Assert.Empty(SceneRangeMerger.Merge(Array.Empty<(double, double)>()));
}
