namespace SmashSnapShot.Wpf.Models;

/// <summary>1 フレームの色判定（勝者マークの色）。</summary>
public enum FrameColor
{
    /// <summary>勝者マークと判定できない（白地でない・有色が混在 等）。</summary>
    None,

    /// <summary>白地に赤の勝者マーク（1P 勝ち）。</summary>
    Red,

    /// <summary>白地に青の勝者マーク（2P 勝ち＝1P 負け）。</summary>
    Blue,
}

/// <summary>試合の勝敗（1P 視点）。</summary>
public enum MatchOutcome
{
    /// <summary>勝ち（赤のマークが優勢）。</summary>
    Win,

    /// <summary>負け（青のマークが優勢）。</summary>
    Lose,

    /// <summary>判定不可（マークが出ない・回線切れ等）。</summary>
    Unknown,
}

/// <summary>
/// 試合の勝敗判定の純粋ロジック（PRC-14・テスト対象）。
/// 試合末尾は「白地に勝者のシリーズマーク（勝者のポート色）」が出る。マークの形はキャラ依存だが
/// 色は必ずポート色の 1 色で、1P 勝ち＝赤／2P 勝ち＝青。画面全体が白＋色は 2 種類だけなので、
/// 色を数えるだけで（位置合わせ不要に）判定できる。I/O（フレーム取り出し）は <c>WinLoseDetectorService</c>。
/// </summary>
public static class WinLoseDetection
{
    // 画素の分類しきい値（RGB 各 0–255。実フレームで校正）。
    private const int WhiteMin = 200;       // R,G,B すべてこれ以上なら白
    private const int ColorMin = 120;       // 赤/青とみなす主色の最低値
    private const int RedOverGB = 50;       // 赤: R が G・B をこれ以上上回る
    private const int BlueOverR = 50;       // 青: B が R をこれ以上上回る
    private const int BlueOverG = 20;       // 青: B が G をこれ以上上回る（ポート青はやや水色寄り）

    // フレームを「赤/青」と採用する条件。
    private const double WhiteRatioMin = 0.70;     // 白画素の最低割合（画面全体が白）
    private const double ColorDominanceMin = 0.90; // 有色（赤+青）のうち一方の色が占める最低割合

    /// <summary>1 フレーム（RGB24・幅×高さ）を分類する。白地に赤/青がはっきり乗っていれば Red/Blue、そうでなければ None。</summary>
    public static FrameColor ClassifyFrame(ReadOnlySpan<byte> rgb, int width, int height)
    {
        var total = width * height;
        if (total <= 0 || rgb.Length < total * 3)
        {
            return FrameColor.None;
        }

        int white = 0, red = 0, blue = 0;
        for (var i = 0; i < total; i++)
        {
            int r = rgb[i * 3], g = rgb[(i * 3) + 1], b = rgb[(i * 3) + 2];

            if (r >= WhiteMin && g >= WhiteMin && b >= WhiteMin)
            {
                white++;
            }
            else if (r >= ColorMin && r - g >= RedOverGB && r - b >= RedOverGB)
            {
                red++;
            }
            else if (b >= ColorMin && b - r >= BlueOverR && b - g >= BlueOverG)
            {
                blue++;
            }
        }

        var colored = red + blue;
        if ((double)white / total < WhiteRatioMin || colored == 0)
        {
            return FrameColor.None;
        }

        if (red >= ColorDominanceMin * colored)
        {
            return FrameColor.Red;
        }

        if (blue >= ColorDominanceMin * colored)
        {
            return FrameColor.Blue;
        }

        return FrameColor.None;
    }

    /// <summary>フレーム色の列から勝敗を多数決で決める。赤も青も無ければ判定不可。</summary>
    public static MatchOutcome Decide(IEnumerable<FrameColor> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        int red = 0, blue = 0;
        foreach (var f in frames)
        {
            if (f == FrameColor.Red) red++;
            else if (f == FrameColor.Blue) blue++;
        }

        if (red == 0 && blue == 0)
        {
            return MatchOutcome.Unknown;
        }

        if (red > blue) return MatchOutcome.Win;
        if (blue > red) return MatchOutcome.Lose;
        return MatchOutcome.Unknown; // 同数は曖昧として判定不可
    }
}
