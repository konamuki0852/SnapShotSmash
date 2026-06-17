namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// <see cref="LabeledSlider"/> の Value と入力欄テキスト（%表示/整数）の相互変換。
/// UIに依存しない純粋ロジックとして切り出し、単体テスト可能にしている。
/// </summary>
public static class SliderValueConversion
{
    /// <summary>Value から入力欄の表示文字列を作る（IsPercent なら ×100 の整数、そうでなければ整数）。</summary>
    public static string ToDisplay(double value, bool isPercent) =>
        isPercent ? Math.Round(value * 100).ToString("0") : value.ToString("0");

    /// <summary>
    /// 入力文字列を解析し、[min,max] にクランプした Value を返す。解析できなければ null
    /// （呼び出し側は現在値を維持する）。IsPercent のときは入力を /100 して倍率に直す。
    /// </summary>
    public static double? TryParseToValue(string? text, bool isPercent, double min, double max)
    {
        if (!double.TryParse(text, out var v)) return null;
        var val = isPercent ? v / 100.0 : v;
        return Math.Clamp(val, min, max);
    }
}
