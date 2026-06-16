using System.Runtime.InteropServices;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 対戦カード(VS画面)からキャラ名をWindows標準OCRで推定する。
///
/// 名前は必ず白文字・背景は黒だが、ゲーム特有の火の粉エフェクト(色付き・ぼけ)が
/// 重なって認識精度がばらつく。そこでOCR前に「白文字だけ」を抜き出す前処理を行う:
///   1) 名前バンド(上部の黒背景が保証される帯)に切り出す
///   2) min(R,G,B)で2値化 — 白(全channel高)だけ残し、火の粉(高彩度)と黒背景を除去
///   3) モルフォロジクローズで火の粉によって途切れた線を繋ぐ
///   4) 黒文字/白背景に整えてOCR
/// さらに左右(1P/2P)を別々に、拡大してOCRし、片側が空なら全体OCRで補完する。
/// キャラ名は必ずアルファベットなので検知はASCII限定（変換後の名前は日本語）。
/// </summary>
public class OcrService
{
    public static bool IsAvailable => OcrEngine.AvailableRecognizerLanguages.Count > 0;

    // キャラ名でない頻出語（英字のみ・大文字化して比較）
    private static readonly HashSet<string> Stop = new()
    {
        "VS", "CPU", "COM", "GO", "GAME", "READY", "FIGHT", "SMASH",
        "PUSH", "START", "TIME", "OK", "P", "PP", "READYTOFIGHT",
        "IP", "IIP", "ZP", "EP", "TP" // 「1P/2P」のOCR誤読除け
    };

    // 名前として採用する最小の文字サイズ比（その範囲内の最大語の面積比）。小さな説明文を除外。
    private const double MinAreaRatio = 0.4;
    // 名前バンド: 対戦カード上部の何割を使うか（背景=黒が保証され、キャラ本体を除外）
    private const double BandFraction = 0.33;
    // 白文字とみなす min(R,G,B) のしきい値（火の粉=高彩度は min が低く除外される）
    private const int WhiteThreshold = 190;

    /// <summary>左右それぞれの名前候補語(読み順)と、診断表示用の読み取り文字列を返す。</summary>
    public async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> Right, string Raw)> DetectFightersAsync(string imagePath)
    {
        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) return (Array.Empty<string>(), Array.Empty<string>(), "");

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        uint half = w / 2;
        uint band = Math.Max(1, (uint)(h * BandFraction)); // 名前バンドの高さ

        // 小さい名前文字を拡大して認識率を上げる（OCRの最大サイズに収まる範囲で）
        uint maxDim = OcrEngine.MaxImageDimension;
        uint scale = 3;
        while (scale > 1 && (w * scale > maxDim || band * scale > maxDim)) scale--;

        // 1P=左半分 / 2P=右半分 を別々にOCR（いずれも上部バンドのみ・白文字2値化）
        var (leftTokens, leftRaw) = await OcrRegionAsync(engine, decoder, 0, half, w, h, band, scale);
        var (rightTokens, rightRaw) = await OcrRegionAsync(engine, decoder, half, w - half, w, h, band, scale);

        // 片側でも空なら全体OCR(バンド・拡大)で位置から補完する
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            var (fl, fr) = await OcrFullSplitAsync(engine, decoder, w, h, band, scale);
            if (leftTokens.Count == 0) { leftTokens = fl; if (leftRaw.Length == 0) leftRaw = string.Join(" ", fl); }
            if (rightTokens.Count == 0) { rightTokens = fr; if (rightRaw.Length == 0) rightRaw = string.Join(" ", fr); }
        }

        var raw = $"1P: {(leftRaw.Length > 0 ? leftRaw : "?")} / 2P: {(rightRaw.Length > 0 ? rightRaw : "?")}";
        return (leftTokens, rightTokens, raw);
    }

    /// <summary>上部バンドの指定範囲を拡大・白文字2値化してOCRし、名前候補語(読み順)と全読み取り語を返す。</summary>
    private static async Task<(IReadOnlyList<string> Tokens, string Raw)> OcrRegionAsync(
        OcrEngine engine, BitmapDecoder decoder, uint x, uint width, uint fullW, uint fullH, uint band, uint scale)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = fullW * scale,
            ScaledHeight = fullH * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = x * scale, Y = 0, Width = width * scale, Height = band * scale }
        };
        var all = new List<string>();
        var words = await RecognizeWordsAsync(engine, decoder, transform, all);
        return (SelectTokens(words), string.Join(" ", all));
    }

    /// <summary>上部バンド全体を拡大・2値化してOCRし、語の中心Xで左右に振り分けて候補語を返す（補完用）。</summary>
    private static async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> Right)> OcrFullSplitAsync(
        OcrEngine engine, BitmapDecoder decoder, uint fullW, uint fullH, uint band, uint scale)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = fullW * scale,
            ScaledHeight = fullH * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = 0, Y = 0, Width = fullW * scale, Height = band * scale }
        };
        var all = new List<string>();
        var words = await RecognizeWordsAsync(engine, decoder, transform, all);
        double mid = fullW * scale / 2.0;
        var left = SelectTokens(words.Where(t => t.X + t.W / 2 < mid).ToList());
        var right = SelectTokens(words.Where(t => t.X + t.W / 2 >= mid).ToList());
        return (left, right);
    }

    /// <summary>切り出し→白文字2値化→OCRを実行し、名前候補となりうる語を集める。allには全ASCII語。</summary>
    private static async Task<List<(double X, double W, double Area, string Name)>> RecognizeWordsAsync(
        OcrEngine engine, BitmapDecoder decoder, BitmapTransform transform, List<string> all)
    {
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

        IsolateWhiteText(bitmap); // 火の粉を除去して白文字のみのクリーンな2値画像に

        var result = await engine.RecognizeAsync(bitmap);

        var words = new List<(double X, double W, double Area, string Name)>();
        foreach (var line in result.Lines)
        {
            foreach (var word in line.Words)
            {
                var name = CleanAlnum(word.Text);
                if (name.Length > 0) all.Add(name);
                var letters = new string(name.Where(char.IsLetter).ToArray());
                if (letters.Length < 2 || Stop.Contains(letters.ToUpperInvariant())) continue;
                var r = word.BoundingRect;
                words.Add((r.X, r.Width, r.Width * r.Height, name));
            }
        }
        return words;
    }

    /// <summary>名前と同程度の大きさの語だけを読み順(左→右)で返す。</summary>
    private static IReadOnlyList<string> SelectTokens(List<(double X, double W, double Area, string Name)> words)
    {
        if (words.Count == 0) return Array.Empty<string>();
        var maxArea = words.Max(t => t.Area);
        return words
            .Where(t => t.Area >= maxArea * MinAreaRatio)
            .OrderBy(t => t.X)
            .Select(t => t.Name)
            .ToList();
    }

    /// <summary>
    /// 白文字だけを抜き出して黒文字/白背景の2値画像にする。
    /// min(R,G,B) が高い画素(=明るく低彩度=白)を文字とし、火の粉(高彩度)や黒背景を除去。
    /// 火の粉で途切れた線はモルフォロジクローズで補修する。
    /// </summary>
    private static unsafe void IsolateWhiteText(SoftwareBitmap bitmap)
    {
        using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.ReadWrite);
        using var reference = buffer.CreateReference();
        ((IMemoryBufferByteAccess)reference).GetBuffer(out byte* data, out uint capacity);

        var desc = buffer.GetPlaneDescription(0);
        int width = desc.Width, height = desc.Height, stride = desc.Stride, start = desc.StartIndex;

        // 1) min(R,G,B) でしきい値判定 → 文字マスク
        var mask = new bool[width * height];
        for (int y = 0; y < height; y++)
        {
            int row = start + stride * y;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x * 4; // BGRA
                int b = data[idx], g = data[idx + 1], r = data[idx + 2];
                int min = b < g ? (b < r ? b : r) : (g < r ? g : r);
                mask[y * width + x] = min >= WhiteThreshold;
            }
        }

        // 2) クローズ(膨張→収縮)で火の粉による線の途切れを繋ぐ
        var closed = Erode(Dilate(mask, width, height), width, height);

        // 3) 書き戻し: 文字→黒, それ以外→白（OCRが得意な黒文字/白背景に）
        for (int y = 0; y < height; y++)
        {
            int row = start + stride * y;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x * 4;
                byte v = closed[y * width + x] ? (byte)0 : (byte)255;
                data[idx] = v; data[idx + 1] = v; data[idx + 2] = v; data[idx + 3] = 255;
            }
        }
    }

    private static bool[] Dilate(bool[] m, int w, int h)
    {
        var o = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool on = false;
                for (int dy = -1; dy <= 1 && !on; dy++)
                    for (int dx = -1; dx <= 1 && !on; dx++)
                    {
                        int ny = y + dy, nx = x + dx;
                        if (ny >= 0 && ny < h && nx >= 0 && nx < w && m[ny * w + nx]) on = true;
                    }
                o[y * w + x] = on;
            }
        return o;
    }

    private static bool[] Erode(bool[] m, int w, int h)
    {
        var o = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool all = true;
                for (int dy = -1; dy <= 1 && all; dy++)
                    for (int dx = -1; dx <= 1 && all; dx++)
                    {
                        int ny = y + dy, nx = x + dx;
                        if (ny < 0 || ny >= h || nx < 0 || nx >= w || !m[ny * w + nx]) all = false;
                    }
                o[y * w + x] = all;
            }
        return o;
    }

    /// <summary>
    /// ASCII英数字以外を除去（漢字・かな・記号・空白）。
    /// 画像のキャラ名は必ずアルファベットなので検知はASCII限定。
    /// 数字はOCR誤読としてあいまい一致のワイルドカードに使うため残す。
    /// </summary>
    private static string CleanAlnum(string s) =>
        new(s.Where(IsAsciiAlnum).ToArray());

    private static bool IsAsciiAlnum(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');
}

/// <summary>SoftwareBitmapの画素バッファへ直接アクセスするためのCOMインターフェース。</summary>
[ComImport]
[Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
unsafe interface IMemoryBufferByteAccess
{
    void GetBuffer(out byte* buffer, out uint capacity);
}
