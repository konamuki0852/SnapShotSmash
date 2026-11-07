using System.Globalization;
using System.IO;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// VS 画面のキャラ名の読み取り（字の見本との照合）の検証（TC-07e）。
/// ゲーム画面をリポジトリに入れないよう、字の見本（FighterNameGlyphs.txt）から字の画像を組み立て、
/// 斜体にして黒地に白で描いたフレームを読み戻す。
/// </summary>
public sealed class FighterNameReaderTests
{
    private const int Width = 1280;
    private const int Height = 720;
    private const double Shear = 0.2;

    private static readonly Dictionary<string, double[]> Glyphs = LoadGlyphs();

    [Fact]
    public void One_line_name_on_the_2P_side_is_read()
    {
        var frame = Frame(("MARIO", rowTop: 30, rowHeight: 40, right: true));

        var reading = Read(frame, right: true);

        Assert.Equal(["MARIO"], reading.Rows);
        Assert.Equal(5, reading.Glyphs.Count);
    }

    [Fact]
    public void One_line_name_on_the_1P_side_is_read_and_the_other_side_is_left_empty()
    {
        var frame = Frame(("PURIN", rowTop: 30, rowHeight: 40, right: false));

        Assert.Equal(["PURIN"], Read(frame, right: false).Rows);
        Assert.Empty(Read(frame, right: true).Rows);
    }

    [Fact]
    public void Two_line_name_is_read_top_row_first()
    {
        var frame = Frame(("DONKEY", rowTop: 24, rowHeight: 22, right: true), ("KONG", rowTop: 54, rowHeight: 22, right: true));

        var rows = Read(frame, right: true).Rows;

        Assert.Equal(["DONKEY", "KONG"], rows);
        Assert.Equal("ドンキーコング", FighterNames.ToJapaneseFromTokens(rows));
    }

    [Fact]
    public void Touching_letters_are_cut_apart()
    {
        // 字の間をあけずに並べる（実際の VS 画面でも斜体の字どうしが接することがある）
        var frame = Frame(gap: 0, ("KAZUYA", rowTop: 30, rowHeight: 40, right: true));

        Assert.Equal(["KAZUYA"], Read(frame, right: true).Rows);
    }

    [Fact]
    public void Frame_without_a_name_gives_no_rows()
    {
        var frame = new byte[Width * Height * 4];
        Fill(frame, 0, 0, Width, Height, 0);

        Assert.Empty(Read(frame, right: false).Rows);
        Assert.Empty(Read(frame, right: true).Rows);
    }

    [Fact]
    public void Scattered_sparks_are_not_read_as_a_name()
    {
        var frame = new byte[Width * Height * 4];
        Fill(frame, 0, 0, Width, Height, 0);
        var random = new Random(1);
        for (var i = 0; i < 60; i++)
        {
            Fill(frame, random.Next(0, Width - 8), random.Next(0, 100), random.Next(2, 8), random.Next(2, 8), 255);
        }

        Assert.Empty(Read(frame, right: false).Rows);
        Assert.Empty(Read(frame, right: true).Rows);
    }

    [Fact]
    public void Glyph_samples_cover_the_letters_of_the_roster()
    {
        Assert.True(Glyphs.Count >= 25, $"字の見本が {Glyphs.Count} 種しかない");
        foreach (var letter in "ABCDEFGHIJKLMNOPRSTUVWXYZ")
        {
            Assert.True(Glyphs.ContainsKey(letter.ToString()), $"{letter} の見本が無い");
        }
    }

    private static SideReading Read(byte[] frame, bool right) => FighterNameReader.ReadSide(frame, Width, Height, Width * 4, right);

    private static byte[] Frame(params (string Text, int rowTop, int rowHeight, bool right)[] rows) => Frame(gap: 6, rows);

    /// <summary>黒地のフレームに、見本から組み立てた字を斜体で白く描く。字は名前帯の右寄せ（VS 画面と同じ）。</summary>
    private static byte[] Frame(int gap, params (string Text, int rowTop, int rowHeight, bool right)[] rows)
    {
        var frame = new byte[Width * Height * 4];
        Fill(frame, 0, 0, Width, Height, 0);
        foreach (var (text, rowTop, rowHeight, right) in rows)
        {
            var shapes = text.Select(c => Shape(Glyphs[c.ToString()], rowHeight)).ToList();
            var total = shapes.Sum(s => s.GetLength(1)) + (gap * (shapes.Count - 1));
            var x = (right ? Width - 120 : (Width / 2) - 120) - total;
            var baseline = rowTop + rowHeight;
            foreach (var shape in shapes)
            {
                int h = shape.GetLength(0), w = shape.GetLength(1);
                for (var yy = 0; yy < h; yy++)
                {
                    var y = baseline - h + yy;
                    // 読み取りは下の行ほど右へずらして斜体を立てるので、逆向きにずらして斜体にする
                    var slant = (int)Math.Round(y * Shear);
                    for (var xx = 0; xx < w; xx++)
                    {
                        if (shape[yy, xx])
                        {
                            Fill(frame, x + xx - slant, y, 1, 1, 255);
                        }
                    }
                }

                x += w + gap;
            }
        }

        return frame;
    }

    /// <summary>見本（縦 16×横 12 の濃さ・幅・高さ）から字の形を組み立てる。</summary>
    private static bool[,] Shape(double[] feature, int rowHeight)
    {
        var w = Math.Max(2, (int)Math.Round(feature[192] / 2 * rowHeight));
        var h = Math.Max(2, (int)Math.Round(feature[193] / 2 * rowHeight));
        var shape = new bool[h, w];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var cy = Math.Min(15, (int)((y + 0.5) * 16 / h));
                var cx = Math.Min(11, (int)((x + 0.5) * 12 / w));
                shape[y, x] = feature[(cy * 12) + cx] >= 0.5;
            }
        }

        return shape;
    }

    private static void Fill(byte[] frame, int x0, int y0, int w, int h, byte v)
    {
        for (var y = y0; y < y0 + h; y++)
        {
            for (var x = x0; x < x0 + w; x++)
            {
                var i = ((y * Width) + x) * 4;
                frame[i] = frame[i + 1] = frame[i + 2] = v;
                frame[i + 3] = 255;
            }
        }
    }

    private static Dictionary<string, double[]> LoadGlyphs()
    {
        using var stream = typeof(OcrService).Assembly.GetManifestResourceStream("FighterNameGlyphs.txt")!;
        using var reader = new StreamReader(stream);
        var glyphs = new Dictionary<string, double[]>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var cells = line.Split('\t');
            glyphs[cells[0]] = [.. cells[2].Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture))];
        }

        return glyphs;
    }
}
