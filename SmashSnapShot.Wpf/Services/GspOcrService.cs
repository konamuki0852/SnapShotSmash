using System.IO;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// キャラ選択画面（クイックプレイ「だれかと（ひとりで）」）の固定領域から
/// 世界戦闘力（GSP）を Windows 標準 OCR で読み取る（PRC-13）。
/// 右下パネル最上段の「世界戦闘力 8,980,527」の行だけを対象にし、
///   - 数値領域: 数値（右寄せ）を含む帯
///   - ラベル領域: 「世界戦闘力」の文字（アンカー照合のみ・出力には使わない）
/// を切り出して別々に OCR する。領域は**フレームサイズ比**で指定（解像度非依存・1080p 基準で設計）。
/// No.1 世界戦闘力・総合世界戦闘力の行は y 帯の外にあり読めない（取り違え防止）。
/// 明背景に暗文字（キャラ名 OCR と逆極性）のため 2 値化はせず拡大のみで読む。
/// </summary>
public class GspOcrService
{
    // 数値領域（フレームサイズ比）。右寄せ・8 桁＋カンマでも収まるよう左に余裕を持たせる
    private const double NumberLeft = 0.72;
    private const double NumberRight = 0.96;
    // ラベル「世界戦闘力」領域（同じ行の左側）
    private const double LabelLeft = 0.55;
    private const double LabelRight = 0.70;
    // 対象行の y 帯（下端は No.1 行より上）
    private const double BandTop = 0.645;
    private const double BandBottom = 0.745;
    // 数字を読みやすくする拡大率（OCR の最大サイズに収まる範囲でクランプ）
    private const uint Scale = 3;

    /// <summary>
    /// フレーム画像から GSP を読む。ラベル領域に「戦闘力」が読めない場合は
    /// キャラ選択画面でないとみなして不検出にする（リザルト画面等の誤検出防止）。
    /// debugDir を指定すると切り出し画像を保存する（領域キャリブレーション用）。
    /// </summary>
    public async Task<(long? Gsp, string Raw)> ReadAsync(string imagePath, string? debugDir = null)
    {
        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
        {
            return (null, "");
        }

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);

        var label = await OcrRegionAsync(engine, decoder, LabelLeft, LabelRight, debugDir, "gsp_label");
        var number = await OcrRegionAsync(engine, decoder, NumberLeft, NumberRight, debugDir, "gsp_number");
        var raw = $"label={label} / number={number}";

        // 「世界戦闘力」の欠け読みに備えて部分一致で照合する
        if (!label.Contains("戦闘力", StringComparison.Ordinal))
        {
            return (null, raw);
        }

        return (GspParsing.TryParse(number, out var gsp) ? gsp : null, raw);
    }

    /// <summary>フレームサイズ比で指定した横帯を拡大して切り出し、OCR の全文を返す。</summary>
    private static async Task<string> OcrRegionAsync(
        OcrEngine engine, BitmapDecoder decoder, double left, double right, string? debugDir, string name)
    {
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        uint x = (uint)(w * left), y = (uint)(h * BandTop);
        uint width = Math.Max(1, (uint)(w * right) - x);
        uint height = Math.Max(1, (uint)(h * BandBottom) - y);

        uint maxDim = OcrEngine.MaxImageDimension;
        uint scale = Scale;
        while (scale > 1 && (w * scale > maxDim || h * scale > maxDim))
        {
            scale--;
        }

        var transform = new BitmapTransform
        {
            ScaledWidth = w * scale,
            ScaledHeight = h * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = x * scale, Y = y * scale, Width = width * scale, Height = height * scale },
        };
        using var bmp = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

        if (debugDir != null)
        {
            await SaveDebugAsync(bmp, debugDir, $"{name}.png");
        }

        var result = await engine.RecognizeAsync(bmp);
        return result.Text ?? "";
    }

    /// <summary>切り出し画像を PNG で保存する（キャリブレーション用。失敗は無視）。</summary>
    private static async Task SaveDebugAsync(SoftwareBitmap bmp, string dir, string fileName)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var folder = await StorageFolder.GetFolderFromPathAsync(dir);
            var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            using var fs = await file.OpenAsync(FileAccessMode.ReadWrite);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fs);
            encoder.SetSoftwareBitmap(bmp);
            await encoder.FlushAsync();
        }
        catch { /* デバッグ画像の保存失敗は致命的でないため無視 */ }
    }
}
