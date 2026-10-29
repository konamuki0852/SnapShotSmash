using System.IO;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace SmashSnapShot.Wpf.Services;

/// <summary>OCR前処理の確認用デバッグ画像（ラベルと一時ファイルパス）。</summary>
public record OcrDebugImage(string Label, string Path);

/// <summary>OCR で読んだ 1 語（左端・上端・幅・高さ、整形した文字）。</summary>
internal readonly record struct OcrWord(double X, double Top, double W, double H, string Name)
{
    public double Area => W * H;
}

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
/// キャラ名は 1 行または 2 行（例: KING K. / ROOL）で表示されるため、語は上の行→下の行・行内は左→右で並べる。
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
    // 白文字とみなす min(R,G,B) のしきい値。Otsu で自動決定し、暴れないようこの範囲にクランプする
    // （名前は明るい白なので下限を設け、アンチエイリアスのフチを失わないよう上限も設ける）。
    private const int WhiteThresholdMin = 170;
    private const int WhiteThresholdMax = 235;
    // 同じ行とみなす上端のずれ（語の高さに対する割合）
    private const double SameRowRatio = 0.5;

    /// <summary>
    /// 左右それぞれの名前候補語(読み順)・診断用文字列・（debugDir指定時は）前処理確認画像を返す。
    /// </summary>
    public async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> Right, string Raw, IReadOnlyList<OcrDebugImage> Debug)>
        DetectFightersAsync(string imagePath, string? debugDir = null)
    {
        var debug = new List<OcrDebugImage>();

        OcrEngine? engine = null;
        try { engine = OcrEngine.TryCreateFromLanguage(new Language("ja")); } catch { }
        engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null) return (Array.Empty<string>(), Array.Empty<string>(), "", debug);

        if (debugDir != null) Directory.CreateDirectory(debugDir);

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
        var (leftTokens, leftRaw) = await OcrRegionAsync(engine, decoder, 0, half, w, h, band, scale, debugDir, "1P", debug);
        var (rightTokens, rightRaw) = await OcrRegionAsync(engine, decoder, half, w - half, w, h, band, scale, debugDir, "2P", debug);

        // 片側でも空なら全体OCR(バンド・拡大)で位置から補完する
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            var (fl, fr) = await OcrFullSplitAsync(engine, decoder, w, h, band, scale);
            if (leftTokens.Count == 0) { leftTokens = fl; if (leftRaw.Length == 0) leftRaw = string.Join(" ", fl); }
            if (rightTokens.Count == 0) { rightTokens = fr; if (rightRaw.Length == 0) rightRaw = string.Join(" ", fr); }
        }

        var raw = $"1P: {(leftRaw.Length > 0 ? leftRaw : "?")} / 2P: {(rightRaw.Length > 0 ? rightRaw : "?")}";
        return (leftTokens, rightTokens, raw, debug);
    }

    /// <summary>上部バンドの指定範囲を拡大・白文字2値化してOCRし、名前候補語(読み順)と全読み取り語を返す。</summary>
    private static async Task<(IReadOnlyList<string> Tokens, string Raw)> OcrRegionAsync(
        OcrEngine engine, BitmapDecoder decoder, uint x, uint width, uint fullW, uint fullH, uint band, uint scale,
        string? debugDir, string sideLabel, List<OcrDebugImage> debug)
    {
        var transform = new BitmapTransform
        {
            ScaledWidth = fullW * scale,
            ScaledHeight = fullH * scale,
            InterpolationMode = BitmapInterpolationMode.Fant,
            Bounds = new BitmapBounds { X = x * scale, Y = 0, Width = width * scale, Height = band * scale }
        };
        using var src = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        using var binarized = IsolateWhiteText(src);

        if (debugDir != null)
        {
            await SaveDebugAsync(src, debugDir, $"{sideLabel}_1_src.png", $"{sideLabel} 元画像（名前バンド）", debug);
            await SaveDebugAsync(binarized, debugDir, $"{sideLabel}_2_bin.png", $"{sideLabel} 前処理後（OCR入力）", debug);
        }

        var all = new List<string>();
        var words = CollectWords(await engine.RecognizeAsync(binarized), all);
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
        using var src = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        using var binarized = IsolateWhiteText(src);

        var all = new List<string>();
        var words = CollectWords(await engine.RecognizeAsync(binarized), all);
        double mid = fullW * scale / 2.0;
        var left = SelectTokens([.. words.Where(t => t.X + t.W / 2 < mid)]);
        var right = SelectTokens([.. words.Where(t => t.X + t.W / 2 >= mid)]);
        return (left, right);
    }

    /// <summary>OCR結果から名前候補となりうる語(位置・大きさ・整形名)を集める。allには全ASCII語。</summary>
    private static List<OcrWord> CollectWords(OcrResult result, List<string> all)
    {
        var words = new List<OcrWord>();
        foreach (var line in result.Lines)
        {
            foreach (var word in line.Words)
            {
                var name = CleanAlnum(word.Text);
                if (name.Length > 0) all.Add(name);
                var letters = new string(name.Where(char.IsLetter).ToArray());
                if (letters.Length < 2 || Stop.Contains(letters.ToUpperInvariant())) continue;
                var r = word.BoundingRect;
                words.Add(new OcrWord(r.X, r.Y, r.Width, r.Height, name));
            }
        }
        return words;
    }

    /// <summary>
    /// 名前と同程度の大きさの語だけを読み順で返す。キャラ名は 2 行のこともあるので、上の行→下の行、行の中は左→右に並べる
    /// （左右の位置だけで並べると 2 行の語が混ざり、連結しても名前にならない）。
    /// </summary>
    internal static IReadOnlyList<string> SelectTokens(IReadOnlyList<OcrWord> words)
    {
        if (words.Count == 0) return Array.Empty<string>();
        var maxArea = words.Max(t => t.Area);
        var rows = new List<List<OcrWord>>();
        foreach (var word in words.Where(t => t.Area >= maxArea * MinAreaRatio).OrderBy(t => t.Top))
        {
            // 上端が今の行の上端から、行の文字の高さの半分以上下にあれば次の行
            var row = rows.Count > 0 ? rows[^1] : null;
            if (row is null || word.Top - row.Min(t => t.Top) > row.Max(t => t.H) * SameRowRatio)
            {
                rows.Add([word]);
            }
            else
            {
                row.Add(word);
            }
        }

        return [.. rows.SelectMany(row => row.OrderBy(t => t.X)).Select(t => t.Name)];
    }

    /// <summary>
    /// 白文字だけを抜き出して黒文字/白背景の2値画像にする。
    /// min(R,G,B) が高い画素(=明るく低彩度=白)を文字とし、火の粉(高彩度)や黒背景を除去。
    /// 火の粉で途切れた線はモルフォロジクローズで補修する。
    /// 画素アクセスはCsWinRTで確実に動く CopyToBuffer / CryptographicBuffer 経由で行う。
    /// </summary>
    private static SoftwareBitmap IsolateWhiteText(SoftwareBitmap src)
    {
        int width = src.PixelWidth, height = src.PixelHeight;
        var ibuf = new Windows.Storage.Streams.Buffer((uint)(width * height * 4));
        src.CopyToBuffer(ibuf);
        CryptographicBuffer.CopyToByteArray(ibuf, out byte[] bytes);

        int stride = bytes.Length / height; // 入力にパディングがあっても対応

        // 1) min(R,G,B) を画素ごとに求め、ヒストグラムから Otsu でしきい値を自動決定する
        //    （白文字=min が高い と 背景・火の粉=min が低い を分離。固定値より明るさのばらつきに強い）。
        var minVals = new byte[width * height];
        var hist = new int[256];
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int idx = row + x * 4; // BGRA
                int b = bytes[idx], g = bytes[idx + 1], r = bytes[idx + 2];
                int min = b < g ? (b < r ? b : r) : (g < r ? g : r);
                minVals[y * width + x] = (byte)min;
                hist[min]++;
            }
        }
        int threshold = Math.Clamp(OtsuThreshold(hist, width * height), WhiteThresholdMin, WhiteThresholdMax);

        var mask = new bool[width * height];
        for (int i = 0; i < mask.Length; i++)
            mask[i] = minVals[i] >= threshold;

        // 2) クローズ(膨張→収縮)で火の粉による線の途切れを繋ぐ
        var closed = Erode(Dilate(mask, width, height), width, height);

        // 3) 黒文字/白背景に整える（OCRが得意な形）。出力はパディング無しの密パック。
        var outBytes = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int idx = (y * width + x) * 4;
                byte v = closed[y * width + x] ? (byte)0 : (byte)255;
                outBytes[idx] = v; outBytes[idx + 1] = v; outBytes[idx + 2] = v; outBytes[idx + 3] = 255;
            }
        }

        var outBuf = CryptographicBuffer.CreateFromByteArray(outBytes);
        return SoftwareBitmap.CreateCopyFromBuffer(outBuf, BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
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
    /// 256 ビンの輝度ヒストグラムから Otsu 法でしきい値（クラス間分散が最大になる境界）を求める。
    /// </summary>
    private static int OtsuThreshold(int[] hist, int total)
    {
        if (total <= 0) return 190;

        double sum = 0;
        for (int t = 0; t < 256; t++) sum += t * (double)hist[t];

        double sumB = 0;
        int weightB = 0;
        double maxVar = -1;
        int best = 190;
        for (int t = 0; t < 256; t++)
        {
            weightB += hist[t];
            if (weightB == 0) continue;
            int weightF = total - weightB;
            if (weightF == 0) break;

            sumB += t * (double)hist[t];
            double meanB = sumB / weightB;
            double meanF = (sum - sumB) / weightF;
            double between = (double)weightB * weightF * (meanB - meanF) * (meanB - meanF);
            if (between > maxVar)
            {
                maxVar = between;
                best = t;
            }
        }

        return best;
    }

    /// <summary>SoftwareBitmapをPNGで一時保存し、確認用リストに追加する（失敗は無視）。</summary>
    private static async Task SaveDebugAsync(SoftwareBitmap bmp, string dir, string fileName, string label, List<OcrDebugImage> debug)
    {
        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(dir);
            var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
            using (var fs = await file.OpenAsync(FileAccessMode.ReadWrite))
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fs);
                encoder.SetSoftwareBitmap(bmp);
                await encoder.FlushAsync();
            }
            debug.Add(new OcrDebugImage(label, file.Path));
        }
        catch { /* デバッグ画像の保存失敗は致命的でないため無視 */ }
    }

    /// <summary>
    /// ASCII英数字以外を除去（漢字・かな・記号・空白）。
    /// 画像のキャラ名は必ずアルファベットなので検知はASCII限定。
    /// キャラ名に数字は無いため「0」は誤読のO（オー）として置換。
    /// 残りの数字はOCR誤読としてあいまい一致のワイルドカードに使うため残す。
    /// </summary>
    private static string CleanAlnum(string s) =>
        new(s.Where(IsAsciiAlnum).Select(c => c == '0' ? 'O' : c).ToArray());

    private static bool IsAsciiAlnum(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');
}
