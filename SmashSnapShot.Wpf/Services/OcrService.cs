using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 対戦カード(VS画面)からキャラ名をWindows標準OCRで推定する。
/// 「1P/2P」の文字に依存せず、語の「位置(左/右半分)」と「大きさ(目立つ語)」で
/// 左右のキャラ名を選ぶ。OCR言語が未導入なら利用不可。
/// </summary>
public class OcrService
{
    public static bool IsAvailable => OcrEngine.AvailableRecognizerLanguages.Count > 0;

    // キャラ名でない頻出語（大文字化して比較）
    private static readonly HashSet<string> Stop = new()
    {
        "VS", "CPU", "COM", "GO", "GAME", "READY", "FIGHT", "SMASH",
        "PUSH", "START", "TIME", "OK", "P", "PP", "READYTOFIGHT"
    };

    public async Task<(string? Left, string? Right, string Raw)> DetectFightersAsync(string imagePath)
    {
        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) return (null, null, "");

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        double width = decoder.PixelWidth;
        using var bitmap = await decoder.GetSoftwareBitmapAsync();

        var result = await engine.RecognizeAsync(bitmap);

        // 語ごとに「中心X・面積(大きさ)・整形名」を集める
        var cands = new List<(double Cx, double Area, string Name)>();
        foreach (var line in result.Lines)
        {
            foreach (var w in line.Words)
            {
                var name = Clean(w.Text);
                if (name.Length < 2 || Stop.Contains(name.ToUpperInvariant())) continue;
                var r = w.BoundingRect;
                cands.Add((r.X + r.Width / 2, r.Width * r.Height, name));
            }
        }

        var mid = width / 2;
        string? left = cands.Where(c => c.Cx < mid).OrderByDescending(c => c.Area).Select(c => c.Name).FirstOrDefault();
        string? right = cands.Where(c => c.Cx >= mid).OrderByDescending(c => c.Area).Select(c => c.Name).FirstOrDefault();

        return (left, right, result.Text);
    }

    /// <summary>文字(英字・かな・漢字)以外を除去。"1P"→"P"、"49%"→"" となる。</summary>
    private static string Clean(string s) =>
        new(s.Where(char.IsLetter).ToArray());
}
