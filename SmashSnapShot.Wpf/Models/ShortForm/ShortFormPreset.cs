namespace SmashSnapShot.Wpf.Models.ShortForm;

public enum ShortFormPreset
{
    YouTubeShorts,
    X
}

/// <summary>プラットフォームごとの既定レイアウト・セーフエリア・長さ上限</summary>
public record PresetDefinition(
    ShortFormPreset Preset,
    string DisplayName,
    double TopBand,        // タイトル帯の高さ(1080x1920座標)
    double MaxDurationSec, // 投稿可能な長さの目安
    double SafeRight,      // 右端のボタン列が被る幅
    double SafeBottom);    // 下端の説明/アクションバーが被る高さ

public static class PresetCatalog
{
    // 出力キャンバスは固定 1080x1920
    public const int CanvasWidth = 1080;
    public const int CanvasHeight = 1920;

    public static readonly IReadOnlyList<PresetDefinition> All = new[]
    {
        new PresetDefinition(ShortFormPreset.YouTubeShorts, "YouTube Shorts", 360, 180, 180, 380),
        new PresetDefinition(ShortFormPreset.X,             "X (Twitter)",    360, 140, 150, 220),
    };

    public static PresetDefinition Get(ShortFormPreset preset) =>
        All.First(p => p.Preset == preset);
}
