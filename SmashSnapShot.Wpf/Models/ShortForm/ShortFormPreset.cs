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
    double SafeBottom,     // 下端の説明/アクションバーが被る高さ
    double SafeTop);       // 上端のステータスバー/Dynamic Island が被る高さ

public static class PresetCatalog
{
    // 出力キャンバスは固定 1080x1920
    public const int CanvasWidth = 1080;
    public const int CanvasHeight = 1920;

    public static readonly IReadOnlyList<PresetDefinition> All = new[]
    {
        new PresetDefinition(ShortFormPreset.YouTubeShorts, "YouTube Shorts", 360, 180, 180, 380, 130),
        // X: iPhone 17 Pro基準。上端のステータスバー/Dynamic Islandを避けて上帯を広げ、
        // 映像を下げ、余裕のある下帯を約半分に。
        new PresetDefinition(ShortFormPreset.X,             "X (Twitter)",    840, 140, 150, 340, 300),
    };

    public static PresetDefinition Get(ShortFormPreset preset) =>
        All.First(p => p.Preset == preset);
}
