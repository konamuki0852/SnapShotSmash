using System.IO;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace SmashSnapShot.Wpf.Services;

/// <summary>確認用の画像（ラベルと一時ファイルパス）。</summary>
public record OcrDebugImage(string Label, string Path);

/// <summary>
/// 対戦カード(VS画面)の 1 フレームから、1P・2P のキャラ名を行ごとの文字列で読む（PRC-09）。
/// 読み取りは字の見本との照合（<see cref="FighterNameReader"/>）で行い、Windows の OCR は使わない
/// （VS 画面の名前は決まったフォントなので見本との照合の方が確実で、OCR の言語機能が無い PC でも動く）。
/// 文字列から正式なキャラ名への変換・複数フレームの多数決は <see cref="FighterNames"/> が行う。
/// </summary>
public class OcrService
{
    /// <summary>
    /// 左右それぞれの名前（行ごとの文字列・上の行から）・診断用文字列・（debugDir 指定時は）確認用画像を返す。
    /// </summary>
    public async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> Right, string Raw, IReadOnlyList<OcrDebugImage> Debug)>
        DetectFightersAsync(string imagePath, string? debugDir = null)
    {
        var debug = new List<OcrDebugImage>();
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(imagePath));
        using var stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        var buffer = new Windows.Storage.Streams.Buffer((uint)(width * height * 4));
        bitmap.CopyToBuffer(buffer);
        CryptographicBuffer.CopyToByteArray(buffer, out byte[] bytes);
        var stride = bytes.Length / height; // 入力にパディングがあっても対応

        var left = FighterNameReader.ReadSide(bytes, width, height, stride, right: false);
        var right = FighterNameReader.ReadSide(bytes, width, height, stride, right: true);

        if (debugDir != null)
        {
            Directory.CreateDirectory(debugDir);
            var half = width / 2;
            await SaveBandAsync(bytes, stride, 0, half, height, debugDir, "1P", debug);
            await SaveReadingAsync(left, debugDir, "1P", debug);
            await SaveBandAsync(bytes, stride, half, width - half, height, debugDir, "2P", debug);
            await SaveReadingAsync(right, debugDir, "2P", debug);
        }

        var raw = $"1P: {Describe(left.Rows)} / 2P: {Describe(right.Rows)}";
        return (left.Rows, right.Rows, raw, debug);
    }

    private static string Describe(IReadOnlyList<string> rows) => rows.Count > 0 ? string.Join(" ", rows) : "?";

    /// <summary>名前帯の元画像（片側）を確認用に保存する。</summary>
    private static async Task SaveBandAsync(byte[] bgra, int stride, int x0, int w, int height, string dir, string side, List<OcrDebugImage> debug)
    {
        var h = Math.Max(1, (int)(height * FighterNameReader.BandFraction));
        var outBytes = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            Array.Copy(bgra, (y * stride) + (x0 * 4), outBytes, y * w * 4, w * 4);
        }

        await SaveDebugAsync(outBytes, w, h, dir, $"{side}_1_src.png", $"{side} 元画像（名前の帯）", debug);
    }

    /// <summary>斜体を立てた 2 値画像に、名前として読んだ字の枠（赤）を描いて確認用に保存する。</summary>
    private static async Task SaveReadingAsync(SideReading reading, string dir, string side, List<OcrDebugImage> debug)
    {
        int w = reading.Width, h = reading.Height;
        var outBytes = new byte[w * h * 4];
        for (var i = 0; i < reading.Mask.Length; i++)
        {
            var v = reading.Mask[i] ? (byte)0 : (byte)255;
            outBytes[i * 4] = v;
            outBytes[(i * 4) + 1] = v;
            outBytes[(i * 4) + 2] = v;
            outBytes[(i * 4) + 3] = 255;
        }

        foreach (var box in reading.Glyphs)
        {
            for (var x = box.X0; x < box.X1; x++)
            {
                Red(outBytes, w, x, box.Y0);
                Red(outBytes, w, x, box.Y1 - 1);
            }

            for (var y = box.Y0; y < box.Y1; y++)
            {
                Red(outBytes, w, box.X0, y);
                Red(outBytes, w, box.X1 - 1, y);
            }
        }

        await SaveDebugAsync(outBytes, w, h, dir, $"{side}_2_bin.png", $"{side} 切り出した字（斜体を立てた白文字・赤枠が 1 字）", debug);
    }

    private static void Red(byte[] bgra, int w, int x, int y)
    {
        var i = ((y * w) + x) * 4;
        bgra[i] = 0;
        bgra[i + 1] = 0;
        bgra[i + 2] = 255;
        bgra[i + 3] = 255;
    }

    /// <summary>BGRA の画素を PNG で一時保存し、確認用リストに追加する（失敗は無視）。</summary>
    private static async Task SaveDebugAsync(byte[] bgra, int w, int h, string dir, string fileName, string label, List<OcrDebugImage> debug)
    {
        try
        {
            using var bmp = SoftwareBitmap.CreateCopyFromBuffer(
                CryptographicBuffer.CreateFromByteArray(bgra), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetFullPath(dir));
            var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            using (var fs = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fs);
                encoder.SetSoftwareBitmap(bmp);
                await encoder.FlushAsync();
            }

            debug.Add(new OcrDebugImage(label, file.Path));
        }
        catch
        {
            // 確認用画像の保存失敗は致命的でないため無視
        }
    }
}
