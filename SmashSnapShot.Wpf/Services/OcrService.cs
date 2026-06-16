using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 対戦カード(VS画面)からキャラ名をWindows標準OCRで推定する。
/// 1P(左半分)と2P(右半分)をそれぞれ切り出し、拡大して別々にOCR(計2回)することで認識率を上げる。
/// 片側が読めなければ全体OCRで補完する。キャラ名は必ずアルファベットなので検知はASCII限定。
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

        // 小さい名前文字を拡大して認識率を上げる（OCRの最大サイズに収まる範囲で）
        uint maxDim = OcrEngine.MaxImageDimension;
        uint scale = 3;
        while (scale > 1 && (w * scale > maxDim || h * scale > maxDim)) scale--;

        // 1P=左半分 / 2P=右半分 を別々にOCR
        var (leftTokens, leftRaw) = await OcrRegionAsync(engine, decoder, 0, half, w, h, scale);
        var (rightTokens, rightRaw) = await OcrRegionAsync(engine, decoder, half, w - half, w, h, scale);

        // 片側でも空なら全体OCR(拡大)で位置から補完する
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            var (fl, fr) = await OcrFullSplitAsync(engine, decoder, w, h, scale);
            if (leftTokens.Count == 0) { leftTokens = fl; if (leftRaw.Length == 0) leftRaw = string.Join(" ", fl); }
            if (rightTokens.Count == 0) { rightTokens = fr; if (rightRaw.Length == 0) rightRaw = string.Join(" ", fr); }
        }

        var raw = $"1P: {(leftRaw.Length > 0 ? leftRaw : "?")} / 2P: {(rightRaw.Length > 0 ? rightRaw : "?")}";
        return (leftTokens, rightTokens, raw);
    }

    /// <summary>画像の指定範囲を拡大して切り出しOCRし、名前候補語(読み順)と全読み取り語を返す。</summary>
    private static async Task<(IReadOnlyList<string> Tokens, string Raw)> OcrRegionAsync(
        OcrEngine engine, BitmapDecoder decoder, uint x, uint width, uint fullW, uint fullH, uint scale)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = fullW * scale,
            ScaledHeight = fullH * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = x * scale, Y = 0, Width = width * scale, Height = fullH * scale }
        };
        var all = new List<string>();
        var words = await RecognizeWordsAsync(engine, decoder, transform, all);
        return (SelectTokens(words), string.Join(" ", all));
    }

    /// <summary>全体を拡大してOCRし、語の中心Xで左右に振り分けて候補語を返す（補完用）。</summary>
    private static async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> Right)> OcrFullSplitAsync(
        OcrEngine engine, BitmapDecoder decoder, uint fullW, uint fullH, uint scale)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = fullW * scale,
            ScaledHeight = fullH * scale,
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        var all = new List<string>();
        var words = await RecognizeWordsAsync(engine, decoder, transform, all);
        double mid = fullW * scale / 2.0;
        var left = SelectTokens(words.Where(t => t.X + t.W / 2 < mid).ToList());
        var right = SelectTokens(words.Where(t => t.X + t.W / 2 >= mid).ToList());
        return (left, right);
    }

    /// <summary>OCRを実行し、名前候補となりうる語(左X・幅・面積・整形名)を集める。allには全ASCII語。</summary>
    private static async Task<List<(double X, double W, double Area, string Name)>> RecognizeWordsAsync(
        OcrEngine engine, BitmapDecoder decoder, BitmapTransform transform, List<string> all)
    {
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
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
    /// ASCII英数字以外を除去（漢字・かな・記号・空白）。
    /// 画像のキャラ名は必ずアルファベットなので検知はASCII限定。
    /// 数字はOCR誤読としてあいまい一致のワイルドカードに使うため残す。
    /// </summary>
    private static string CleanAlnum(string s) =>
        new(s.Where(IsAsciiAlnum).ToArray());

    private static bool IsAsciiAlnum(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');
}
