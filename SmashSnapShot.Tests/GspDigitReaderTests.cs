using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// 世界戦闘力の数値帯の字の切り出し（TC-13a の補助。PRC-13）。合成した帯で、箱の外の帯を捨て、数字とカンマを左から順に分けることを確かめる。
/// 数字の見分けの正しさは実フレームのテスト（TC-13e・<see cref="GspOcrRealFrameTests"/>）で確かめる。
/// </summary>
public sealed class GspDigitReaderTests
{
    private const int W = 160;
    private const int H = 44;

    [Fact]
    public void Glyphs_split_digits_and_commas_and_drop_parts_outside_the_box()
    {
        var image = Blank();
        Fill(image, 0, 0, 10, H);         // 左の斜めの帯（上下の縁に接する）→ 捨てる
        Fill(image, 30, 8, 16, 28);       // 数字
        Fill(image, 50, 8, 16, 28);       // 数字
        Fill(image, 70, 28, 5, 12);       // カンマ（低くて下に寄る）
        Fill(image, 80, 8, 16, 28);       // 数字
        Fill(image, 100, 8, 2, 2);        // 小さな点 → 捨てる
        Fill(image, 150, 0, 10, H);       // 右の背景（上下の縁に接する）→ 捨てる

        var glyphs = GspDigitReader.Glyphs(image, W, H, W * 4);

        Assert.Equal([30, 50, 70, 80], glyphs.Select(g => g.X));
        Assert.Equal([false, false, true, false], glyphs.Select(g => g.IsComma));
        Assert.All(glyphs.Where(g => !g.IsComma), g => Assert.Equal(GspDigitReader.FeatureLength, g.Feature!.Length));
    }

    [Fact]
    public void Read_returns_null_without_digits()
    {
        Assert.Null(GspDigitReader.Read(Blank(), W, H, W * 4));
    }

    private static byte[] Blank()
    {
        var image = new byte[W * H * 4];
        for (var i = 0; i < image.Length; i += 4)
        {
            image[i] = 245;     // B
            image[i + 1] = 235; // G
            image[i + 2] = 230; // R
            image[i + 3] = 255;
        }

        return image;
    }

    private static void Fill(byte[] image, int x0, int y0, int w, int h)
    {
        for (var y = y0; y < Math.Min(H, y0 + h); y++)
        {
            for (var x = x0; x < Math.Min(W, x0 + w); x++)
            {
                var i = ((y * W) + x) * 4;
                image[i] = 130;
                image[i + 1] = 115;
                image[i + 2] = 100;
            }
        }
    }
}
