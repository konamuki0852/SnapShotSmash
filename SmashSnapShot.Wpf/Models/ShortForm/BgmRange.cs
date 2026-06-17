namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>
/// BGM 使用区間 [In, Out] の整合性を保つクランプ。In は Out より <see cref="MinGap"/> 以上手前、
/// Out は In より <see cref="MinGap"/> 以上後ろに保ち、区間が空・反転になるのを防ぐ。純粋ロジック。
/// </summary>
public static class BgmRange
{
    /// <summary>IN/OUT があけるべき最小間隔（秒）。</summary>
    public const double MinGap = 0.1;

    /// <summary>新しい IN を、現在の OUT より MinGap 以上手前に収める（0未満にはしない）。範囲内ならそのまま返す。</summary>
    public static double ClampIn(double newIn, double currentOut) =>
        currentOut > 0 && newIn > currentOut - MinGap ? Math.Max(0, currentOut - MinGap) : newIn;

    /// <summary>新しい OUT を、現在の IN より MinGap 以上後ろに保つ。範囲内ならそのまま返す。</summary>
    public static double ClampOut(double newOut, double currentIn) =>
        newOut < currentIn + MinGap ? currentIn + MinGap : newOut;
}
