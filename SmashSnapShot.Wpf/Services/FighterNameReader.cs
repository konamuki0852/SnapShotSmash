using System.Globalization;
using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>名前帯で切り出した 1 字の位置（斜体を立てた 2 値画像の座標）。</summary>
internal readonly record struct GlyphBox(int X0, int Y0, int X1, int Y1);

/// <summary>片側の名前帯を読んだ結果（確認用の 2 値画像と字の位置を含む）。</summary>
/// <param name="Rows">名前の行ごとの文字列（上の行から。英大文字のみ）。</param>
/// <param name="Mask">斜体を立てた 2 値画像（true＝白い文字）。</param>
/// <param name="Width">2 値画像の幅。</param>
/// <param name="Height">2 値画像の高さ。</param>
/// <param name="Glyphs">名前として読んだ字の位置。</param>
internal sealed record SideReading(IReadOnlyList<string> Rows, bool[] Mask, int Width, int Height, IReadOnlyList<GlyphBox> Glyphs);

/// <summary>
/// VS 画面の名前帯から、キャラ名を 1 字ずつ切り出して字の見本と照合し、行ごとの文字列を読む（PRC-09）。
///
/// 名前は決まったフォント（白い太字の斜体）で表示されるため、汎用の OCR より字の見本との照合の方が確実に読める
/// （Windows OCR の ja エンジンは 2 行の小さい名前や英字を数字・かなに読み違えやすい）。手順:
///   1) 名前帯（画面の上 14%）の片側を、min(R,G,B) が高い画素＝白い文字として 2 値化する
///   2) 斜体を立てる（下の行ほど右へずらす）。字どうしが離れて切り出しやすくなる
///   3) 字の部品に分け、十分な高さの部品を縦の位置で行にまとめる（名前は 1〜2 行）
///   4) 横に重なる部品を 1 字にまとめ、幅が広すぎる部品（接した字）は縦の投影の谷で切る
///   5) 字を縦 16×横 12 に面積平均で縮め、字の幅・高さと合わせた特徴を見本と比べ、最も近い字にする
/// 見本から遠い字ばかりの行（試合中の画面の文字や火の粉）は名前ではないとして捨てる。
/// 字の見本（Data/FighterNameGlyphs.txt）は実録画の VS 画面から作った字ごとの特徴の平均。
/// </summary>
internal static class FighterNameReader
{
    // 名前帯: 画面の上から何割か（名前はこの中に 1〜2 行で表示される。下のプレイヤー名・キャラの絵は入れない）
    internal const double BandFraction = 0.14;
    // 白い文字とみなす min(R,G,B) のしきい値（Otsu で決め、この範囲に収める）
    private const int ThresholdMin = 200;
    private const int ThresholdMax = 235;
    // 斜体の傾き（下へ 1 画素につき右へずらす量）
    private const double Shear = 0.2;
    // 字の部品とみなす高さ（名前帯の高さに対する割合）と、最も高い部品に対する割合（火の粉・ピリオド等を除く）
    private const double MinPartHeight = 0.12;
    private const double MinPartHeightOfTallest = 0.45;
    // 同じ行とみなす縦の中心のずれ（部品の高さに対する割合）
    private const double SameRow = 0.5;
    // 名前の行とみなす高さ（最も高い行に対する割合）
    private const double MinRowHeightOfTallest = 0.6;
    // 部品が 1 つだけの行を名前とみなす幅（行の高さに対する割合。1 字だけの行は名前ではない）
    private const double MinSingleRowWidth = 1.2;
    // 横にこの割合以上重なる部品は 1 字（& の一部など）
    private const double MergeOverlap = 0.6;
    // 接した字を切る: 字の幅が行の高さのこの倍より広いとき、縦の投影が行の高さのこの割合以下の谷で切る
    private const double SplitWidth = 1.3;
    private const double SplitValley = 0.3;
    private const double SplitMinPiece = 0.28;
    // 特徴: 字を縦 16×横 12 に面積平均で縮める
    private const int FeatureW = 12;
    private const int FeatureH = 16;
    private const int FeatureLength = (FeatureW * FeatureH) + 2;
    // 字と見本の距離の中央値がこれより大きい行は名前ではない
    private const double RowRejectDistance = 8.0;

    private const string GlyphResourceName = "FighterNameGlyphs.txt";

    private static readonly Lazy<IReadOnlyList<(string Text, double[] Feature)>> Templates = new(LoadTemplates);

    /// <summary>フレーム（BGRA）の片側（1P＝左半分・2P＝右半分）の名前を、上の行から順に読む。</summary>
    internal static SideReading ReadSide(byte[] bgra, int width, int height, int stride, bool right)
    {
        var (mask, w, h) = Binarize(bgra, width, height, stride, right);
        var labels = Label(mask, w, h, out var parts);
        var rows = FindRows(parts, h);

        var texts = new List<string>();
        var boxes = new List<GlyphBox>();
        foreach (var row in rows)
        {
            var glyphs = Glyphs(row, labels, w);
            if (glyphs.Count == 0)
            {
                continue;
            }

            var text = Recognize(glyphs);
            if (text is null)
            {
                continue;
            }

            texts.Add(text);
            boxes.AddRange(glyphs.Select(g => g.Box));
        }

        return new SideReading(texts, mask, w, h, boxes);
    }

    /// <summary>名前帯の片側を白い文字で 2 値化し、斜体を立てる。</summary>
    private static (bool[] Mask, int W, int H) Binarize(byte[] bgra, int width, int height, int stride, bool right)
    {
        var half = width / 2;
        var x0 = right ? half : 0;
        var w = right ? width - half : half;
        var h = Math.Max(1, (int)(height * BandFraction));

        var minVals = new byte[w * h];
        var hist = new int[256];
        for (var y = 0; y < h; y++)
        {
            var row = y * stride;
            for (var x = 0; x < w; x++)
            {
                var i = row + ((x0 + x) * 4);
                int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                var min = Math.Min(b, Math.Min(g, r));
                minVals[(y * w) + x] = (byte)min;
                hist[min]++;
            }
        }

        var threshold = Math.Clamp(OtsuThreshold(hist, w * h), ThresholdMin, ThresholdMax);

        // 斜体を立てる: 下の行ほど右へずらす（x' = x + Shear*y）
        var ew = w + (int)Math.Ceiling(h * Shear);
        var mask = new bool[ew * h];
        for (var y = 0; y < h; y++)
        {
            var dx = (int)Math.Round(y * Shear);
            for (var x = 0; x < w; x++)
            {
                mask[(y * ew) + x + dx] = minVals[(y * w) + x] >= threshold;
            }
        }

        return (mask, ew, h);
    }

    /// <summary>256 ビンのヒストグラムから Otsu 法でしきい値（クラス間分散が最大になる境界）を求める。</summary>
    internal static int OtsuThreshold(int[] hist, int total)
    {
        if (total <= 0)
        {
            return 190;
        }

        double sum = 0;
        for (var t = 0; t < 256; t++)
        {
            sum += t * (double)hist[t];
        }

        double sumB = 0;
        var weightB = 0;
        double maxVar = -1;
        var best = 190;
        for (var t = 0; t < 256; t++)
        {
            weightB += hist[t];
            if (weightB == 0)
            {
                continue;
            }

            var weightF = total - weightB;
            if (weightF == 0)
            {
                break;
            }

            sumB += t * (double)hist[t];
            var meanB = sumB / weightB;
            var meanF = (sum - sumB) / weightF;
            var between = (double)weightB * weightF * (meanB - meanF) * (meanB - meanF);
            if (between > maxVar)
            {
                maxVar = between;
                best = t;
            }
        }

        return best;
    }

    /// <summary>白い画素のつながり（8 近傍）ごとに番号を振る。番号は左上から走査して最初に見つけた順（1 から）。</summary>
    private static int[] Label(bool[] mask, int w, int h, out List<Part> parts)
    {
        var labels = new int[mask.Length];
        parts = [];
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || labels[start] != 0)
            {
                continue;
            }

            var id = parts.Count + 1;
            var part = new Part(id, start % w, start / w);
            labels[start] = id;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int px = p % w, py = p / w;
                part.Include(px, py);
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
                        if (mask[n] && labels[n] == 0)
                        {
                            labels[n] = id;
                            stack.Push(n);
                        }
                    }
                }
            }

            parts.Add(part);
        }

        return labels;
    }

    /// <summary>字の部品を行にまとめ、名前の行（上から順）を返す。</summary>
    private static List<Row> FindRows(List<Part> parts, int bandHeight)
    {
        var tall = parts.Where(p => p.Height >= bandHeight * MinPartHeight).ToList();
        if (tall.Count == 0)
        {
            return [];
        }

        var tallest = tall.Max(p => p.Height);
        var rows = new List<Row>();
        foreach (var part in tall.Where(p => p.Height >= tallest * MinPartHeightOfTallest).OrderBy(p => p.CenterY))
        {
            var last = rows.Count > 0 ? rows[^1] : null;
            if (last is not null && Math.Abs(part.CenterY - last.CenterY) < part.Height * SameRow)
            {
                last.Items.Add(part);
                last.CenterY = last.Items.Average(p => p.CenterY);
            }
            else
            {
                rows.Add(new Row(part));
            }
        }

        var highest = rows.Max(r => r.MaxHeight);
        return [.. rows.Where(r => r.MaxHeight >= highest * MinRowHeightOfTallest
            && (r.Items.Count >= 2 || r.Items[0].Width > r.Height * MinSingleRowWidth))];
    }

    /// <summary>行の部品を字に分ける（横に重なる部品は 1 字、接した字は切る）。左から順。</summary>
    private static List<Glyph> Glyphs(Row row, int[] labels, int w)
    {
        var groups = new List<Group>();
        foreach (var part in row.Items.OrderBy(p => p.X0))
        {
            if (groups.Count > 0)
            {
                var g = groups[^1];
                var overlap = Math.Min(g.X1, part.X1) - Math.Max(g.X0, part.X0);
                if (overlap >= Math.Min(g.X1 - g.X0, part.Width) * MergeOverlap)
                {
                    g.Add(part);
                    continue;
                }
            }

            groups.Add(new Group(part));
        }

        var glyphs = new List<Glyph>();
        foreach (var g in groups)
        {
            int gw = g.X1 - g.X0, gh = g.Y1 - g.Y0;
            var img = new bool[gh, gw];
            for (var y = 0; y < gh; y++)
            {
                for (var x = 0; x < gw; x++)
                {
                    img[y, x] = g.Labels.Contains(labels[((g.Y0 + y) * w) + g.X0 + x]);
                }
            }

            foreach (var (a, b) in Split(img, 0, gw, row.Height))
            {
                int top = -1, bottom = -1;
                for (var y = 0; y < gh; y++)
                {
                    for (var x = a; x < b; x++)
                    {
                        if (img[y, x])
                        {
                            if (top < 0)
                            {
                                top = y;
                            }

                            bottom = y;
                            break;
                        }
                    }
                }

                if (top < 0)
                {
                    continue;
                }

                var box = new GlyphBox(g.X0 + a, g.Y0 + top, g.X0 + b, g.Y0 + bottom + 1);
                glyphs.Add(new Glyph(box, Feature(img, a, b, top, bottom + 1, box, row.Height)));
            }
        }

        return glyphs;
    }

    /// <summary>幅が字 1 つより広い部品を、縦の投影の谷で切る。返り値は列の範囲 [a, b) の並び。</summary>
    private static List<(int A, int B)> Split(bool[,] img, int a, int b, double rowHeight)
    {
        var width = b - a;
        if (width <= rowHeight * SplitWidth)
        {
            return [(a, b)];
        }

        var minPiece = (int)(rowHeight * SplitMinPiece);
        var best = -1;
        var bestCount = 0;
        for (var x = minPiece; x < width - minPiece; x++)
        {
            var count = 0;
            for (var y = 0; y < img.GetLength(0); y++)
            {
                if (img[y, a + x])
                {
                    count++;
                }
            }

            if (best < 0 || count < bestCount)
            {
                best = x;
                bestCount = count;
            }
        }

        if (best < 0 || bestCount > rowHeight * SplitValley)
        {
            return [(a, b)];
        }

        return [.. Split(img, a, a + best, rowHeight), .. Split(img, a + best, b, rowHeight)];
    }

    /// <summary>字の特徴: 縦 16×横 12 に面積平均で縮めた濃さと、字の幅・高さ（行の高さに対する割合の 2 倍）。</summary>
    private static double[] Feature(bool[,] img, int a, int b, int top, int bottom, GlyphBox box, double rowHeight)
    {
        int gw = b - a, gh = bottom - top;
        var wx = AreaWeights(gw, FeatureW);
        var wy = AreaWeights(gh, FeatureH);
        var cols = new double[gh, FeatureW];
        for (var y = 0; y < gh; y++)
        {
            for (var x = 0; x < gw; x++)
            {
                if (!img[top + y, a + x])
                {
                    continue;
                }

                for (var j = 0; j < FeatureW; j++)
                {
                    cols[y, j] += wx[j, x];
                }
            }
        }

        var feature = new double[FeatureLength];
        for (var i = 0; i < FeatureH; i++)
        {
            for (var j = 0; j < FeatureW; j++)
            {
                double v = 0;
                for (var y = 0; y < gh; y++)
                {
                    v += wy[i, y] * cols[y, j];
                }

                feature[(i * FeatureW) + j] = v;
            }
        }

        feature[FeatureLength - 2] = (box.X1 - box.X0) / rowHeight * 2;
        feature[FeatureLength - 1] = (box.Y1 - box.Y0) / rowHeight * 2;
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

    /// <summary>行の字を見本と照合して文字列にする。名前らしくない行（見本から遠い字ばかり）は null。</summary>
    private static string? Recognize(List<Glyph> glyphs)
    {
        var templates = Templates.Value;
        if (templates.Count == 0)
        {
            return null;
        }

        var text = new System.Text.StringBuilder();
        var distances = new List<double>();
        foreach (var glyph in glyphs)
        {
            var best = 0;
            var bestDistance = double.MaxValue;
            for (var t = 0; t < templates.Count; t++)
            {
                var d = Distance(glyph.Feature, templates[t].Feature);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = t;
                }
            }

            distances.Add(bestDistance);
            var ch = templates[best].Text;
            // 英字は大文字にそろえる（Wii の i・Mr. の r も名前の照合では大文字）。& と / は名前の照合に使わない
            if (ch.All(char.IsLetter))
            {
                text.Append(ch.ToUpperInvariant());
            }
        }

        return Median(distances) > RowRejectDistance ? null : text.ToString();
    }

    private static double Distance(double[] a, double[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var d = a[i] - b[i];
            sum += d * d;
        }

        return sum;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>字の見本を埋め込みリソースから読む（字・見本の数・特徴）。</summary>
    private static IReadOnlyList<(string Text, double[] Feature)> LoadTemplates()
    {
        using var stream = typeof(FighterNameReader).Assembly.GetManifestResourceStream(GlyphResourceName);
        if (stream is null)
        {
            AppLog.Warn("Fighter.Glyphs", "字の見本が見つかりません");
            return [];
        }

        using var reader = new StreamReader(stream);
        var templates = new List<(string, double[])>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var cells = line.Split('\t');
            var feature = cells[2].Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (feature.Length == FeatureLength)
            {
                templates.Add((cells[0], feature));
            }
        }

        return templates;
    }

    /// <summary>白い画素のつながり 1 つ（外接矩形）。</summary>
    private sealed class Part(int id, int x, int y)
    {
        public int Id { get; } = id;
        public int X0 { get; private set; } = x;
        public int Y0 { get; private set; } = y;
        public int X1 { get; private set; } = x + 1;
        public int Y1 { get; private set; } = y + 1;
        public int Width => X1 - X0;
        public int Height => Y1 - Y0;
        public double CenterY => (Y0 + Y1) / 2.0;

        public void Include(int px, int py)
        {
            X0 = Math.Min(X0, px);
            Y0 = Math.Min(Y0, py);
            X1 = Math.Max(X1, px + 1);
            Y1 = Math.Max(Y1, py + 1);
        }
    }

    /// <summary>名前の 1 行（部品の並び）。Height は部品の高さの中央値。</summary>
    private sealed class Row(Part first)
    {
        public List<Part> Items { get; } = [first];
        public double CenterY { get; set; } = first.CenterY;
        public double Height => Median([.. Items.Select(p => (double)p.Height)]);
        public int MaxHeight => Items.Max(p => p.Height);
    }

    /// <summary>1 字にまとめる部品の束。</summary>
    private sealed class Group(Part first)
    {
        public HashSet<int> Labels { get; } = [first.Id];
        public int X0 { get; private set; } = first.X0;
        public int X1 { get; private set; } = first.X1;
        public int Y0 { get; private set; } = first.Y0;
        public int Y1 { get; private set; } = first.Y1;

        public void Add(Part part)
        {
            Labels.Add(part.Id);
            X0 = Math.Min(X0, part.X0);
            X1 = Math.Max(X1, part.X1);
            Y0 = Math.Min(Y0, part.Y0);
            Y1 = Math.Max(Y1, part.Y1);
        }
    }

    private sealed record Glyph(GlyphBox Box, double[] Feature);
}
