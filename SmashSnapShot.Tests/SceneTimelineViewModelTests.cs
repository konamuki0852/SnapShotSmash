using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>タイムライン表示（SCR-12）の位置・幅・目盛り算出の検証。</summary>
public class SceneTimelineViewModelTests
{
    private const double S = SceneTimelineViewModel.PixelsPerSecond; // 8

    private static SceneViewModel Scene(int i, string file, double start, double end) =>
        new(i, new SceneInfo("rec", file, start, end, ""), preselected: false);

    [Fact]
    public void Single_file_positions_are_proportional_to_time()
    {
        var scenes = new[]
        {
            Scene(0, "a.mp4", 0, 10),
            Scene(1, "a.mp4", 10, 30),
            Scene(2, "a.mp4", 30, 100),
        };

        var vm = new SceneTimelineViewModel(scenes);

        Assert.Equal(3, vm.Blocks.Count);
        Assert.Equal(0 * S, vm.Blocks[0].LeftPx, 3);
        Assert.Equal(10 * S, vm.Blocks[0].WidthPx, 3);
        Assert.Equal(10 * S, vm.Blocks[1].LeftPx, 3);
        Assert.Equal(20 * S, vm.Blocks[1].WidthPx, 3);
        Assert.Equal(30 * S, vm.Blocks[2].LeftPx, 3);
        Assert.Equal(70 * S, vm.Blocks[2].WidthPx, 3);
        // 総尺 100s → 幅 100*8 + 余白40
        Assert.Equal(100 * S + 40, vm.TotalWidthPx, 3);
    }

    [Fact]
    public void Ticks_are_every_minute_with_mmss_labels()
    {
        var vm = new SceneTimelineViewModel(new[] { Scene(0, "a.mp4", 0, 150) }); // 2分30秒

        // 0:00 / 1:00 / 2:00 の 3 本
        Assert.Equal(3, vm.Ticks.Count);
        Assert.Equal("0:00", vm.Ticks[0].Label);
        Assert.Equal("1:00", vm.Ticks[1].Label);
        Assert.Equal("2:00", vm.Ticks[2].Label);
        Assert.Equal(60 * S, vm.Ticks[1].LeftPx, 3);
    }

    [Fact]
    public void Multiple_files_are_concatenated_with_offset()
    {
        var scenes = new[]
        {
            Scene(0, "a.mp4", 0, 50),  // ファイルA
            Scene(1, "b.mp4", 0, 30),  // ファイルB（Aの後ろに連結）
        };

        var vm = new SceneTimelineViewModel(scenes);

        Assert.Equal(0, vm.Blocks[0].LeftPx, 3);
        Assert.Equal(50 * S, vm.Blocks[0].WidthPx, 3);
        // B は A の長さ(50s)ぶんオフセット
        Assert.Equal(50 * S, vm.Blocks[1].LeftPx, 3);
        Assert.Equal(30 * S, vm.Blocks[1].WidthPx, 3);
        Assert.Equal((50 + 30) * S + 40, vm.TotalWidthPx, 3);
    }

    [Fact]
    public void Block_shares_the_same_scene_instance_for_selection()
    {
        var s = Scene(0, "a.mp4", 0, 10);
        var vm = new SceneTimelineViewModel(new[] { s });

        Assert.Same(s, vm.Blocks[0].Scene);
    }
}
