using System.Globalization;
using System.IO;
using System.Text;

namespace SmashSnapShot.Wpf.Services;

/// <summary>数値帯で切り出した 1 字（カンマか数字）。<see cref="Feature"/> は数字だけ（カンマは null）。</summary>
internal sealed record DigitGlyph(int X, bool IsComma, double[]? Feature);

/// <summary>
/// 世界戦闘力の数値帯（READY to FIGHT のパネル）の数字を 1 字ずつ切り出して字の見本と照合し、「16,237,363」の形の文字列にする（PRC-13）。
///
/// 数字は決まったフォント（明るい箱の上の暗い灰色の太字）で表示されるため、汎用の OCR より字の見本との照合の方が確実に読める
/// （Windows OCR の ja エンジンは「7」を「み」「乙」等に読み違え、英語エンジンの無い環境では数字を読めないことがある）。手順:
///   1) 切り出した帯の明るさを Otsu 法で 2 値化し、暗い画素＝字とする
///   2) 字の部品に分け、帯の上下の縁に接する部品（箱の外の斜めの帯・背景）と小さな部品を捨てる
///   3) 最も高い部品に近い高さの部品を数字、低くて下に寄った部品をカンマとする
///   4) 数字を縦 12×横 8 に面積平均で縮め、字の幅・高さと合わせた特徴を見本と比べ、最も近い数字にする
/// 見本から遠い数字があれば読めないとする（数値の画面でない・ぼやけている）。
/// 字の見本（Data/GspDigitGlyphs.txt）は実録画の READY to FIGHT の画面から作った数字ごとの特徴の平均。
/// </summary>
internal static class GspDigitReader
{
    // 数字とみなす高さ（最も高い部品に対する割合）
    private const double DigitHeightOfTallest = 0.75;
    // カンマとみなす高さ（数字の高さに対する割合の範囲）と、上端の位置（数字の上端から、数字の高さに対する割合）
    private const double CommaMinHeight = 0.2;
    private const double CommaMaxHeight = 0.6;
    private const double CommaMinTop = 0.5;
    // 部品とみなす最小の画素数
    private const int MinPartPixels = 6;
    // 特徴: 数字を縦 12×横 8 に面積平均で縮める
    private const int FeatureW = 8;
    private const int FeatureH = 12;
    internal const int FeatureLength = (FeatureW * FeatureH) + 2;
    // 数字と見本の距離がこれより大きい数字があれば読めないとする
    private const double DigitRejectDistance = 6.0;

    private const string GlyphResourceName = "GspDigitGlyphs.txt";

    private static readonly Lazy<IReadOnlyList<(char Digit, double[] Feature)>> Templates = new(LoadTemplates);

    /// <summary>数値帯（BGRA）を読み、「16,237,363」のような文字列にする。読めなければ null。</summary>
    internal static string? Read(byte[] bgra, int width, int height, int stride)
    {
        var templates = Templates.Value;
        var glyphs = Glyphs(bgra, width, height, stride);
        if (templates.Count == 0 || !glyphs.Any(g => !g.IsComma))
        {
            return null;
        }

        var text = new StringBuilder();
        foreach (var glyph in glyphs)
        {
            if (glyph.IsComma)
            {
                text.Append(',');
                continue;
            }

            var (digit, distance) = Nearest(glyph.Feature!, templates);
            if (distance > DigitRejectDistance)
            {
                return null;
            }

            text.Append(digit);
        }

        return text.ToString();
    }

    /// <summary>数値帯の字を左から順に切り出す（見本づくりにも使う）。</summary>
    internal static IReadOnlyList<DigitGlyph> Glyphs(byte[] bgra, int width, int height, int stride)
    {
        var mask = Binarize(bgra, width, height, stride);
        var parts = Label(mask, width, height)
            .Where(p => p.Y0 > 0 && p.Y1 < height - 1 && p.Pixels >= MinPartPixels)
            .ToList();
        if (parts.Count == 0)
        {
            return [];
        }

        var tallest = parts.Max(p => p.Height);
        var digits = parts.Where(p => p.Height >= tallest * DigitHeightOfTallest).ToList();
        var digitHeight = digits.Select(p => (double)p.Height).Order().ElementAt(digits.Count / 2);
        var digitTop = digits.Select(p => (double)p.Y0).Order().ElementAt(digits.Count / 2);
        var left = digits.Min(p => p.X0);

        var glyphs = new List<DigitGlyph>();
        foreach (var part in parts.Where(p => p.X0 >= left).OrderBy(p => p.X0))
        {
            if (digits.Contains(part))
            {
                glyphs.Add(new DigitGlyph(part.X0, false, Feature(mask, width, part, digitHeight)));
            }
            else if (part.Height >= digitHeight * CommaMinHeight && part.Height <= digitHeight * CommaMaxHeight
                && part.Y0 - digitTop >= digitHeight * CommaMinTop)
            {
                glyphs.Add(new DigitGlyph(part.X0, true, null));
            }
        }

        return glyphs;
    }

    /// <summary>最も近い見本の数字と距離。</summary>
    internal static (char Digit, double Distance) Nearest(double[] feature, IReadOnlyList<(char Digit, double[] Feature)> templates)
    {
        var best = '?';
        var bestDistance = double.MaxValue;
        foreach (var (digit, template) in templates)
        {
            double sum = 0;
            for (var i = 0; i < feature.Length; i++)
            {
                var d = feature[i] - template[i];
                sum += d * d;
            }

            if (sum < bestDistance)
            {
                bestDistance = sum;
                best = digit;
            }
        }

        return (best, bestDistance);
    }

    /// <summary>明るさ（輝度）を Otsu 法で 2 値化する（true＝暗い字）。</summary>
    private static bool[] Binarize(byte[] bgra, int width, int height, int stride)
    {
        var luma = new byte[width * height];
        var hist = new int[256];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * stride) + (x * 4);
                var v = (byte)(((bgra[i] * 29) + (bgra[i + 1] * 150) + (bgra[i + 2] * 77)) >> 8);
                luma[(y * width) + x] = v;
                hist[v]++;
            }
        }

        var threshold = FighterNameReader.OtsuThreshold(hist, width * height);
        var mask = new bool[luma.Length];
        for (var i = 0; i < luma.Length; i++)
        {
            mask[i] = luma[i] <= threshold;
        }

        return mask;
    }

    /// <summary>字の画素のつながり（8 近傍）を外接矩形と画素数にする。</summary>
    private static List<Part> Label(bool[] mask, int w, int h)
    {
        var seen = new bool[mask.Length];
        var parts = new List<Part>();
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start])
            {
                continue;
            }

            int x0 = start % w, y0 = start / w, x1 = x0, y1 = y0, pixels = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int px = p % w, py = p / w;
                pixels++;
                x0 = Math.Min(x0, px);
                x1 = Math.Max(x1, px);
                y0 = Math.Min(y0, py);
                y1 = Math.Max(y1, py);
                for (var dy = -1; dy <= 1; dy++)
                {
                    var ny = py + dy;
                    if (ny < 0 || ny >= h)
                    {
                        continue;
                    }

                    for (var dx = -1; dx <= 1; dx++)
                    {
                        var nx = px + dx;
                        if (nx < 0 || nx >= w)
                        {
                            continue;
                        }

                        var n = (ny * w) + nx;
                        if (mask[n] && !seen[n])
                        {
                            seen[n] = true;
                            stack.Push(n);
                        }
                    }
                }
            }

            parts.Add(new Part(x0, y0, x1, y1, pixels));
        }

        return parts;
    }

    /// <summary>数字を縦 12×横 8 に面積平均で縮め、字の幅・高さ（数字の高さに対する割合 ×2）を足した特徴。</summary>
    private static double[] Feature(bool[] mask, int w, Part part, double digitHeight)
    {
        int gw = part.Width, gh = part.Height;
        var wx = AreaWeights(gw, FeatureW);
        var wy = AreaWeights(gh, FeatureH);
        var feature = new double[FeatureLength];
        for (var y = 0; y < gh; y++)
        {
            for (var x = 0; x < gw; x++)
            {
                if (!mask[((part.Y0 + y) * w) + part.X0 + x])
                {
                    continue;
                }

                for (var i = 0; i < FeatureH; i++)
                {
                    if (wy[i, y] == 0)
                    {
                        continue;
                    }

                    for (var j = 0; j < FeatureW; j++)
                    {
                        feature[(i * FeatureW) + j] += wy[i, y] * wx[j, x];
                    }
                }
            }
        }

        feature[FeatureLength - 2] = gw / digitHeight * 2;
        feature[FeatureLength - 1] = gh / digitHeight * 2;
        return feature;
    }

    /// <summary>長さ n を count 個の区間に面積平均するための重み（count × n）。</summary>
    private static double[,] AreaWeights(int n, int count)
    {
        var weights = new double[count, n];
        var step = (double)n / count;
        for (var i = 0; i < count; i++)
        {
            double from = i * step, to = (i + 1) * step;
            for (var x = (int)Math.Floor(from); x < Math.Min(n, (int)Math.Ceiling(to)); x++)
            {
                var overlap = Math.Min(to, x + 1) - Math.Max(from, x);
                if (overlap > 0)
                {
                    weights[i, x] = overlap / step;
                }
            }
        }

        return weights;
    }

    /// <summary>字の見本を埋め込みリソースから読む（数字・見本の数・特徴）。</summary>
    private static IReadOnlyList<(char Digit, double[] Feature)> LoadTemplates()
    {
        using var stream = typeof(GspDigitReader).Assembly.GetManifestResourceStream(GlyphResourceName);
        if (stream is null)
        {
            AppLog.Warn("Gsp.Glyphs", "数字の見本が見つかりません");
            return [];
        }

        using var reader = new StreamReader(stream);
        var templates = new List<(char, double[])>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var cells = line.Split('\t');
            var feature = cells[2].Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (cells[0].Length == 1 && feature.Length == FeatureLength)
            {
                templates.Add((cells[0][0], feature));
            }
        }

        return templates;
    }

    private sealed record Part(int X0, int Y0, int X1, int Y1, int Pixels)
    {
        public int Width => X1 - X0 + 1;

        public int Height => Y1 - Y0 + 1;
    }
}
