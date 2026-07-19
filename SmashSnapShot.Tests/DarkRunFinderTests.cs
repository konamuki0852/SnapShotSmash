using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

public class DarkRunFinderTests
{
    // 30fps想定でパケット列を組み立てる。size 大=ゲームプレイ / 小=暗転。
    private static List<(double Pts, long Size, bool IsKey)> Build(params (int Count, long Size, bool Key)[] runs)
    {
        var list = new List<(double, long, bool)>();
        double t = 0;
        const double dt = 1.0 / 30;
        foreach (var (count, size, key) in runs)
            for (int i = 0; i < count; i++)
            {
                // 各runの先頭だけ key 指定（実動画のキーフレーム配置に近い）
                list.Add((t, size, key && i == 0));
                t += dt;
            }
        return list;
    }

    [Fact]
    public void Empty_returns_empty()
    {
        Assert.Empty(DarkRunFinder.Find(new List<(double, long, bool)>()));
    }

    [Fact]
    public void All_gameplay_returns_no_candidate()
    {
        var packets = Build((100, 10000, false));
        Assert.Empty(DarkRunFinder.Find(packets));
    }

    [Fact]
    public void Black_run_is_detected()
    {
        // ゲームプレイ → 0.5秒ほどの暗転(小パケット) → ゲームプレイ
        var packets = Build((60, 10000, false), (16, 40, false), (60, 10000, false));
        var runs = DarkRunFinder.Find(packets);
        Assert.Single(runs);
        // 暗転は 60フレーム目(=2.0秒)付近から始まる
        Assert.True(runs[0].Start >= 1.9 && runs[0].Start <= 2.1, $"start={runs[0].Start}");
        Assert.True(runs[0].End - runs[0].Start >= 0.3);
    }

    [Fact]
    public void Short_run_below_min_is_ignored()
    {
        // 0.1秒(3フレーム)だけの小パケットは候補にしない
        var packets = Build((60, 10000, false), (3, 40, false), (60, 10000, false));
        Assert.Empty(DarkRunFinder.Find(packets, minRunSeconds: 0.3));
    }

    [Fact]
    public void Keyframe_inside_black_run_does_not_split_it()
    {
        // 暗転の途中にキーフレーム(サイズは閾値より大きい)が入っても1区間のまま
        var packets = Build((60, 10000, false), (8, 40, false), (1, 5000, true), (8, 40, false), (60, 10000, false));
        var runs = DarkRunFinder.Find(packets);
        Assert.Single(runs);
        Assert.True(runs[0].End - runs[0].Start >= 0.5, $"len={runs[0].End - runs[0].Start}");
    }

    [Fact]
    public void Two_black_runs_separated_by_gameplay_give_two_candidates()
    {
        var packets = Build(
            (60, 10000, false), (16, 40, false),
            (60, 10000, false), (16, 40, false),
            (60, 10000, false));
        Assert.Equal(2, DarkRunFinder.Find(packets).Count);
    }

    // 回帰: CBR（固定ビットレート）エンコードでは暗転フレームも一定サイズにパディングされ、
    // 「小さいパケット」にならないため、パケットサイズ走査（粗検出）では暗転を検出できない。
    // このとき候補は空になり、VideoDetectorService は復号ベースのフル検出へフォールバックする。
    [Fact]
    public void Cbr_padded_black_is_not_detected_by_packet_size()
    {
        // 暗転区間もゲームプレイと同程度（むしろやや大きい）一定サイズにパディングされている想定
        var packets = Build((60, 20000, false), (16, 25000, false), (60, 18000, false));
        Assert.Empty(DarkRunFinder.Find(packets));
    }
}
