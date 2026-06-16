using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 対戦カード(VS画面)からキャラ名をWindows標準OCRで推定する。
/// 1P(左半分)と2P(右半分)をそれぞれ切り出して別々にOCR(計2回)することで認識率を上げる。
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

    // 名前として採用する最小の文字サイズ比（その半分内の最大語の面積比）。小さな説明文を除外。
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

        // 1P=左半分 / 2P=右半分 を別々にOCR
        var (leftTokens, leftRaw) = await OcrHalfAsync(engine, decoder, 0, half, h);
        var (rightTokens, rightRaw) = await OcrHalfAsync(engine, decoder, half, w - half, h);

        var raw = $"1P: {(leftRaw.Length > 0 ? leftRaw : "?")} / 2P: {(rightRaw.Length > 0 ? rightRaw : "?")}";
        return (leftTokens, rightTokens, raw);
    }

    /// <summary>画像の指定範囲を切り出してOCRし、名前候補語(読み順)と全読み取り語を返す。</summary>
    private static async Task<(IReadOnlyList<string> Tokens, string Raw)> OcrHalfAsync(
        OcrEngine engine, BitmapDecoder decoder, uint x, uint width, uint height)
    {
        var transform = new BitmapTransform
        {
            Bounds = new BitmapBounds { X = x, Y = 0, Width = width, Height = height }
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

        var result = await engine.RecognizeAsync(bitmap);

        var words = new List<(double X, double Area, string Name)>();
        var all = new List<string>();
        foreach (var line in result.Lines)
        {
            foreach (var word in line.Words)
            {
                var name = CleanAlnum(word.Text);
                if (name.Length > 0) all.Add(name);
                var letters = new string(name.Where(char.IsLetter).ToArray());
                if (letters.Length < 2 || Stop.Contains(letters.ToUpperInvariant())) continue;
                var r = word.BoundingRect;
                words.Add((r.X, r.Width * r.Height, name));
            }
        }

        IReadOnlyList<string> tokens = Array.Empty<string>();
        if (words.Count > 0)
        {
            var maxArea = words.Max(t => t.Area);
            tokens = words
                .Where(t => t.Area >= maxArea * MinAreaRatio) // 名前と同程度の大きさだけ
                .OrderBy(t => t.X)                            // 読み順（連結用）
                .Select(t => t.Name)
                .ToList();
        }

        return (tokens, string.Join(" ", all));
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
