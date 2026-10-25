using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>勝敗判定の純粋ロジック（フレーム分類・多数決）の検証。</summary>
public class WinLoseDetectionTests
{
    // 指定した画素数の RGB24 フレームを作る（白／赤／青／その他の順に並べる）。
    private static byte[] Frame(int white, int red, int blue, int other)
    {
        var px = new List<(byte R, byte G, byte B)>();
        px.AddRange(Enumerable.Repeat<(byte, byte, byte)>((255, 255, 255), white));
        px.AddRange(Enumerable.Repeat<(byte, byte, byte)>((255, 0, 0), red));
        px.AddRange(Enumerable.Repeat<(byte, byte, byte)>((0, 0, 255), blue));
        px.AddRange(Enumerable.Repeat<(byte, byte, byte)>((100, 100, 100), other)); // 灰＝白でも赤でも青でもない
        var bytes = new byte[px.Count * 3];
        for (var i = 0; i < px.Count; i++)
        {
            bytes[i * 3] = px[i].R;
            bytes[(i * 3) + 1] = px[i].G;
            bytes[(i * 3) + 2] = px[i].B;
        }
        return bytes;
    }

    [Fact]
    public void ClassifyFrame_white_background_with_red_is_red()
    {
        // 10 画素: 白8 + 赤2 → 白70%以上・有色は赤100% → 赤
        Assert.Equal(FrameColor.Red, WinLoseDetection.ClassifyFrame(Frame(8, 2, 0, 0), 10, 1));
    }

    [Fact]
    public void ClassifyFrame_white_background_with_blue_is_blue()
    {
        Assert.Equal(FrameColor.Blue, WinLoseDetection.ClassifyFrame(Frame(8, 0, 2, 0), 10, 1));
    }

    [Fact]
    public void ClassifyFrame_mixed_red_and_blue_is_none()
    {
        // 白8 + 赤1 + 青1 → 有色のうち一方が9割に満たない → なし
        Assert.Equal(FrameColor.None, WinLoseDetection.ClassifyFrame(Frame(8, 1, 1, 0), 10, 1));
    }

    [Fact]
    public void ClassifyFrame_not_enough_white_is_none()
    {
        // 白5 + 赤5 → 白が70%未満 → なし
        Assert.Equal(FrameColor.None, WinLoseDetection.ClassifyFrame(Frame(5, 5, 0, 0), 10, 1));
    }

    [Fact]
    public void ClassifyFrame_all_white_no_color_is_none()
    {
        Assert.Equal(FrameColor.None, WinLoseDetection.ClassifyFrame(Frame(10, 0, 0, 0), 10, 1));
    }

    [Fact]
    public void ClassifyFrame_short_buffer_is_none()
    {
        Assert.Equal(FrameColor.None, WinLoseDetection.ClassifyFrame(new byte[5], 10, 1));
    }

    [Fact]
    public void Decide_red_majority_is_win()
    {
        Assert.Equal(MatchOutcome.Win, WinLoseDetection.Decide([FrameColor.Red, FrameColor.Red, FrameColor.None, FrameColor.Blue]));
    }

    [Fact]
    public void Decide_blue_majority_is_lose()
    {
        Assert.Equal(MatchOutcome.Lose, WinLoseDetection.Decide([FrameColor.Blue, FrameColor.Blue, FrameColor.Red]));
    }

    [Fact]
    public void Decide_no_color_is_unknown()
    {
        Assert.Equal(MatchOutcome.Unknown, WinLoseDetection.Decide([FrameColor.None, FrameColor.None]));
    }

    [Fact]
    public void Decide_tie_is_unknown()
    {
        Assert.Equal(MatchOutcome.Unknown, WinLoseDetection.Decide([FrameColor.Red, FrameColor.Blue]));
    }

    [Fact]
    public void Decide_empty_is_unknown()
    {
        Assert.Equal(MatchOutcome.Unknown, WinLoseDetection.Decide([]));
    }
}
