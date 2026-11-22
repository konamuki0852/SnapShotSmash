using System.IO;
using SmashSnapShot.Wpf.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// キャラ選択後の READY to FIGHT 画面（クイックプレイ「だれかと（ひとりで）」）の固定領域から
/// 世界戦闘力（GSP）と総合世界戦闘力を読み取る（PRC-13）。
/// 右下パネルの最上段「世界戦闘力 8,980,527」（自分キャラの値）と 3 段目「総合世界戦闘力 11,897,209」を対象にし、各段の
///   - ラベル領域: 「世界戦闘力」「総合世界戦闘力」の文字。Windows 標準 OCR（日本語）で読み、その段の画面かどうかの照合だけに使う
///   - 数値領域: 数値（右寄せ）を含む帯。字の見本との照合（<see cref="GspDigitReader"/>）で読む
/// を切り出す。領域は**フレームサイズ比**で指定（解像度非依存・1080p 基準で設計。720p でも同じ値を読めることを確認済み）。
/// 数値に OCR を使わないのは、日本語エンジンが「7→み」と誤読したり先頭の「1」を落としたりし（「12,953,923」が「2,953,923」）、
/// 書式どおりの誤った値になることがあるため。2 段目の No.1 世界戦闘力は読まない（自分キャラの値との取り違え防止）。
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
    // 3 段目（総合世界戦闘力）の数値領域とラベル領域（1080p の実フレームで最上段の 243px 下。数値の左右は最上段と同じ）
    private const double TotalNumberLeft = 0.775, TotalNumberTop = 0.889, TotalNumberRight = 0.953, TotalNumberBottom = 0.941;
    private const double TotalLabelLeft = 0.557, TotalLabelTop = 0.893, TotalLabelRight = 0.690, TotalLabelBottom = 0.937;
    // クロップの安全マージン（フレームサイズ比）。指定領域の縁で文字が欠けないよう各辺を少し広げる。
    private const double RegionPad = 0.008;
    // ラベルを読みやすくする拡大率（OCR の最大サイズに収まる範囲でクランプ）
    private const uint Scale = 3;

    /// <summary>
    /// フレーム画像から世界戦闘力と総合世界戦闘力を読む。各段のラベル領域に目印の文字が読めない場合は
    /// その段を不検出にする（リザルト画面等の誤検出防止）。
    /// debugDir を指定するとラベルの切り出し画像を保存する（領域キャリブレーション用）。
    /// </summary>
    public async Task<(GspValues Values, string Raw)> ReadAsync(string imagePath, string? debugDir = null)
    {
        OcrEngine? jaEngine = null;
        try { jaEngine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        jaEngine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (jaEngine is null)
        {
            return (GspValues.None, "");
        }

        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);

        // 「世界戦闘力」の照合。OCR は文字間に空白を入れる（「世 界 戦 闘 力」）ので空白を除いて照合する。
        // さらに OCR は「闘→間」「力→カ」等を誤読するため、確実に読める先頭「世界」を目印にする
        // （数値帯の 7〜8 桁フォーマット＋固定位置が強いゲートのため、ラベルは緩めでも誤検出は起きにくい）。
        var label = await OcrRegionAsync(jaEngine, decoder, LabelLeft, LabelTop, LabelRight, LabelBottom, debugDir, "gsp_label");
        var (gsp, number) = Matches(label, "世界", "戦闘力")
            ? await ReadNumberAsync(decoder, NumberLeft, NumberTop, NumberRight, NumberBottom)
            : (null, "");
        // 総合の段は「総合」を目印にする（最上段・2 段目のラベルには無い語）
        var totalLabel = await OcrRegionAsync(jaEngine, decoder, TotalLabelLeft, TotalLabelTop, TotalLabelRight, TotalLabelBottom, debugDir, "gsp_total_label");
        var (total, totalNumber) = Matches(totalLabel, "総合")
            ? await ReadNumberAsync(decoder, TotalNumberLeft, TotalNumberTop, TotalNumberRight, TotalNumberBottom)
            : (null, "");
        var raw = $"label={label} / number={number} / totalLabel={totalLabel} / totalNumber={totalNumber}";
        return (new GspValues(gsp, total), raw);
    }

    /// <summary>数値帯を字の見本との照合で読み、書式どおりの値にする（読めた文字列も返す）。</summary>
    private static async Task<(long? Value, string Raw)> ReadNumberAsync(BitmapDecoder decoder, double left, double top, double right, double bottom)
    {
        var (bgra, width, height, stride) = await CropAsync(decoder, left, top, right, bottom);
        var digits = GspDigitReader.Read(bgra, width, height, stride);
        return (GspParsing.TryParse(digits, out var value) ? value : null, digits ?? "");
    }

    /// <summary>フレーム画像の数値帯（世界戦闘力または総合）を等倍で切り出す（見本づくり・調査用）。</summary>
    internal static async Task<(byte[] Bgra, int Width, int Height, int Stride)> CropNumberAsync(string imagePath, bool total)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(imagePath));
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return total
            ? await CropAsync(decoder, TotalNumberLeft, TotalNumberTop, TotalNumberRight, TotalNumberBottom)
            : await CropAsync(decoder, NumberLeft, NumberTop, NumberRight, NumberBottom);
    }

    /// <summary>フレームサイズ比で指定した矩形を安全マージン込みで等倍のまま切り出し、BGRA の画素にする。</summary>
    private static async Task<(byte[] Bgra, int Width, int Height, int Stride)> CropAsync(
        BitmapDecoder decoder, double left, double top, double right, double bottom)
    {
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        double l = Math.Clamp(left - RegionPad, 0, 1), t = Math.Clamp(top - RegionPad, 0, 1);
        double r = Math.Clamp(right + RegionPad, 0, 1), b = Math.Clamp(bottom + RegionPad, 0, 1);
        uint x = (uint)(w * l), y = (uint)(h * t);
        uint width = Math.Max(1, (uint)(w * r) - x);
        uint height = Math.Max(1, (uint)(h * b) - y);
        var transform = new BitmapTransform { Bounds = new BitmapBounds { X = x, Y = y, Width = width, Height = height } };
        using var bmp = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        var buffer = new Windows.Storage.Streams.Buffer(width * height * 4);
        bmp.CopyToBuffer(buffer);
        CryptographicBuffer.CopyToByteArray(buffer, out byte[] bytes);
        return (bytes, (int)width, (int)height, bytes.Length / (int)height);
    }

    /// <summary>空白を除いたラベルに目印のどれかが含まれるか。</summary>
    private static bool Matches(string label, params string[] anchors)
    {
        var compact = new string(label.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return anchors.Any(a => compact.Contains(a, StringComparison.Ordinal));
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
