using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 対戦カード(VS画面)の「1P 〇〇 / 2P 〇〇」表記をWindows標準OCRで読み取り、
/// 左右のキャラ名を推定する。OCR言語が未導入なら利用不可。
/// </summary>
public class OcrService
{
    public static bool IsAvailable => OcrEngine.AvailableRecognizerLanguages.Count > 0;

    // 行テキスト例: "1P PURIN" / "2Ｐ ゾンビ"
    private static readonly Regex LineRegex =
        new(@"^\s*([12])\s*[PpＰ]\s*(.+?)\s*$", RegexOptions.Compiled);

    public async Task<(string? Left, string? Right, string Raw)> DetectFightersAsync(string imagePath)
    {
        // 日本語OCRがあれば優先（VS画面が日本語表記のとき日本語で読む）
        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) return (null, null, "");

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync();

        var result = await engine.RecognizeAsync(bitmap);

        string? left = null, right = null;
        foreach (var line in result.Lines)
        {
            var m = LineRegex.Match(line.Text);
            if (!m.Success) continue;
            var name = Clean(m.Groups[2].Value);
            if (name.Length == 0) continue;
            if (m.Groups[1].Value == "1") left ??= name;
            else right ??= name;
        }

        return (left, right, result.Text);
    }

    /// <summary>ハッシュタグに使えるよう空白・記号を除去</summary>
    private static string Clean(string s)
    {
        var t = s.Trim();
        // 末尾につきやすいダメージ%やノイズを軽く除去
        t = Regex.Replace(t, @"[\s%＋\-_.,:;/\\|]+", "");
        return t;
    }
}
