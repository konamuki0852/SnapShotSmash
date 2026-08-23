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
    // 検出領域（フレームサイズ比・「GSP領域ピッカー」で指定した値）。数値帯とラベル帯は
    // それぞれ独立した矩形（左右だけでなく上下も個別）。比率なので解像度に依存しない
    // （1080p でも 720p でも同じ位置を指す）。位置を変えるにはピッカーで取り直してここを差し替える。
    // 数値領域: 世界戦闘力の数字
    private const double NumberLeft = 0.775, NumberTop = 0.664, NumberRight = 0.953, NumberBottom = 0.716;
    // ラベル領域: 「世界戦闘力」の文字（キャラ選択画面かどうかの照合に使う。出力には使わない）
    private const double LabelLeft = 0.557, LabelTop = 0.668, LabelRight = 0.654, LabelBottom = 0.712;
    // クロップの安全マージン（フレームサイズ比）。指定領域の縁で文字が欠けないよう各辺を少し広げる
    // （特に数値の左端が欠けると「8→し」等に誤読されるため、指定がややタイトでも拾えるようにする）。
    private const double RegionPad = 0.008;
    // 数字を読みやすくする拡大率（OCR の最大サイズに収まる範囲でクランプ）
    private const uint Scale = 3;

    /// <summary>
    /// フレーム画像から GSP を読む。ラベル領域に「戦闘力」が読めない場合は
    /// キャラ選択画面でないとみなして不検出にする（リザルト画面等の誤検出防止）。
    /// debugDir を指定すると切り出し画像を保存する（領域キャリブレーション用）。
    /// </summary>
    public async Task<(long? Gsp, string Raw)> ReadAsync(string imagePath, string? debugDir = null)
    {
        // ラベル「世界戦闘力」は日本語エンジンで読む。
        OcrEngine? jaEngine = null;
        try { jaEngine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        jaEngine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (jaEngine is null)
        {
            return (null, "");
        }

        // 数値は英語エンジンの方が桁を正確に読む（日本語エンジンは「8→し」等、数字をかなに誤読しやすい）。
        // 英語が未導入の環境では日本語/既定エンジンにフォールバックする。
        OcrEngine? numEngine = null;
        try { numEngine = OcrEngine.TryCreateFromLanguage(new Language("en")); } catch { }
        numEngine ??= jaEngine;

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);

        var label = await OcrRegionAsync(jaEngine, decoder, LabelLeft, LabelTop, LabelRight, LabelBottom, debugDir, "gsp_label");
        var number = await OcrRegionAsync(numEngine, decoder, NumberLeft, NumberTop, NumberRight, NumberBottom, debugDir, "gsp_number");
        var raw = $"label={label} / number={number}";

        // 「世界戦闘力」の照合。OCR は文字間に空白を入れる（「世 界 戦 闘 力」）ので空白を除いて照合する。
        // さらに OCR は「闘→間」「力→カ」等を誤読するため、確実に読める先頭「世界」を目印にする
        // （数値帯の 7〜8 桁フォーマット＋固定位置が強いゲートのため、ラベルは緩めでも誤検出は起きにくい）。
        var labelCompact = new string(label.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (!(labelCompact.Contains("世界", StringComparison.Ordinal) || labelCompact.Contains("戦闘力", StringComparison.Ordinal)))
        {
            return (null, raw);
        }

        return (GspParsing.TryParse(number, out var gsp) ? gsp : null, raw);
    }

    /// <summary>フレームサイズ比で指定した矩形（左/上/右/下）を安全マージン込みで拡大して切り出し、OCR の全文を返す。</summary>
    private static async Task<string> OcrRegionAsync(
        OcrEngine engine, BitmapDecoder decoder,
        double left, double top, double right, double bottom, string? debugDir, string name)
    {
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        double l = Math.Clamp(left - RegionPad, 0, 1), t = Math.Clamp(top - RegionPad, 0, 1);
        double r = Math.Clamp(right + RegionPad, 0, 1), b = Math.Clamp(bottom + RegionPad, 0, 1);
        uint x = (uint)(w * l), y = (uint)(h * t);
        uint width = Math.Max(1, (uint)(w * r) - x);
        uint height = Math.Max(1, (uint)(h * b) - y);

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
