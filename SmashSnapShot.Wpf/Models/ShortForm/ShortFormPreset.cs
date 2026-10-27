namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>ショート動画の出力先プラットフォーム（既定レイアウトと最長尺が異なる）。</summary>
public enum ShortFormPreset
{
    YouTubeShorts,
    X
}

/// <summary>
/// プラットフォームごとの行構成（1080x1920座標）。
/// 上から: ステータスバー / 上部コントロール / タイトル / 本体動画 / コメント / 下部コントロール。
/// 本体動画の高さは元動画のアスペクトから算出し、コメント行が残りを吸収する。
/// </summary>
public record PresetDefinition(
    ShortFormPreset Preset,
    string DisplayName,
    double StatusBarH,      // スマホのステータスバー/電池表示（予約・黒）
    double TopControlsH,    // アプリ上部コントロール（戻るボタン等。予約・黒）
    double TitleH,          // タイトル行
    double BottomControlsH, // アプリ下部コントロール（予約・黒）
    double MaxDurationSec)  // 残す範囲の最長尺。double.PositiveInfinity は長さ無制限
{
    /// <summary>支援技術に読ませる名前（選択肢の項目名になる）。</summary>
    public override string ToString() => DisplayName;
}

/// <summary>プラットフォーム別の既定レイアウト（<see cref="PresetDefinition"/>）の一覧と取得。キャンバスは1080x1920固定。</summary>
public static class PresetCatalog
{
    public const int CanvasWidth = 1080;
    public const int CanvasHeight = 1920;

    public static readonly IReadOnlyList<PresetDefinition> All = new[]
    {
        // iPhone 17 Pro 基準。ステータスバー/Dynamic Island・各アプリのコントロール領域を予約。
        new PresetDefinition(ShortFormPreset.YouTubeShorts, "YouTube Shorts", 130, 90, 220, 360, 180),
        // X は長さ無制限（500MB以下なら長尺も投稿可）。Infinity で「上限なし」を表す
        new PresetDefinition(ShortFormPreset.X,             "X (Twitter)",    130, 120, 240, 340, double.PositiveInfinity),
    };

    public static PresetDefinition Get(ShortFormPreset preset) =>
        All.First(p => p.Preset == preset);
}
