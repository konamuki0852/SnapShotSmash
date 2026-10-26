namespace SmashSnapShot.Wpf.Models;

/// <summary>検出プロファイル（SCR-19-I01）。</summary>
public enum DetectionProfile
{
    /// <summary>標準（無音＋試合冒頭の暗転）。</summary>
    Standard,

    /// <summary>無音のみ（速い）。</summary>
    SilenceOnly,

    /// <summary>暗転のみ（音声が使えない録画向け・全尺走査）。</summary>
    BlackOnly,

    /// <summary>カスタム（設定の値をそのまま使う）。</summary>
    Custom,
}

/// <summary>切れ目検出に渡すパラメータ一式（試合とみなす長さを含む）。</summary>
public sealed record DetectionParameters(
    bool SilenceEnabled,
    int SilenceThresholdDb,
    int SilenceHoldMs,
    bool BlackEnabled,
    int BlackScanSeconds,
    int BlackHoldMs,
    int BattleMinSeconds);

/// <summary>
/// 検出プロファイルから検出パラメータを決める（PRC-02。純粋ロジック）。カスタム以外は固定値で、
/// 試合とみなす長さだけは全プロファイル共通（設定の値）を使う。
/// </summary>
public static class DetectionProfiles
{
    /// <summary>標準の無音しきい値（dB）。試合中の BGM はこれを下回らず、暗転時のみ下回る（実測で校正）。</summary>
    public const int StandardSilenceThresholdDb = -72;

    /// <summary>標準の無音の最短継続（ms）。</summary>
    public const int StandardSilenceHoldMs = 500;

    /// <summary>標準の試合冒頭の暗転走査（秒）。</summary>
    public const int StandardBlackScanSeconds = 40;

    /// <summary>標準の暗転の最短継続（ms）。</summary>
    public const int StandardBlackHoldMs = 50;

    /// <summary>標準の試合とみなす長さ（秒）。</summary>
    public const int StandardBattleMinSeconds = 20;

    /// <summary>設定の既定値（＝標準の値）。</summary>
    public static DetectionParameters Defaults { get; } = new(
        true, StandardSilenceThresholdDb, StandardSilenceHoldMs,
        true, StandardBlackScanSeconds, StandardBlackHoldMs,
        StandardBattleMinSeconds);

    /// <summary>プロファイルの検出パラメータ。<paramref name="custom"/> はカスタムの値と、共通の試合とみなす長さに使う。</summary>
    public static DetectionParameters Resolve(DetectionProfile profile, DetectionParameters custom) => profile switch
    {
        DetectionProfile.Standard => Defaults with { BattleMinSeconds = custom.BattleMinSeconds },
        DetectionProfile.SilenceOnly => Defaults with { BlackEnabled = false, BattleMinSeconds = custom.BattleMinSeconds },
        DetectionProfile.BlackOnly => Defaults with { SilenceEnabled = false, BattleMinSeconds = custom.BattleMinSeconds },
        _ => custom,
    };

    /// <summary>
    /// v1.x の設定値から、引き継ぐプロファイルを決める（PRC-21）。検出の値が標準と同じなら標準、違えばカスタム（値はそのまま）。
    /// 試合とみなす長さは共通なので比べない。
    /// </summary>
    public static DetectionProfile FromLegacySettings(DetectionParameters legacy) =>
        legacy with { BattleMinSeconds = Defaults.BattleMinSeconds } == Defaults ? DetectionProfile.Standard : DetectionProfile.Custom;

    /// <summary>画面に出す短い名前（取り込み画面の「検出: …」）。</summary>
    public static string Label(DetectionProfile profile) => profile switch
    {
        DetectionProfile.SilenceOnly => "無音のみ",
        DetectionProfile.BlackOnly => "暗転のみ",
        DetectionProfile.Custom => "カスタム",
        _ => "標準（無音＋暗転）",
    };

    /// <summary>設定に保存するトークン。</summary>
    public static string ToToken(DetectionProfile profile) => profile switch
    {
        DetectionProfile.SilenceOnly => "silence_only",
        DetectionProfile.BlackOnly => "black_only",
        DetectionProfile.Custom => "custom",
        _ => "standard",
    };

    /// <summary>トークンをプロファイルにする。未知・null は null（呼び出し側で v1.x の値から決める）。</summary>
    public static DetectionProfile? FromToken(string? token) => token switch
    {
        "standard" => DetectionProfile.Standard,
        "silence_only" => DetectionProfile.SilenceOnly,
        "black_only" => DetectionProfile.BlackOnly,
        "custom" => DetectionProfile.Custom,
        _ => null,
    };
}
