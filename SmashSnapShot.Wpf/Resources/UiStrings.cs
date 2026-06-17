namespace SmashSnapShot.Wpf.Resources;

/// <summary>
/// UIで複数箇所に現れるユーザー向け文字列の集約（重複排除＋将来の多言語化の seam）。
/// 現状アプリは日本語のみ。多言語化する場合は、ここを ResourceManager(.resx) 等へ差し替える起点にする。
/// 個別画面に固有の文言は各 XAML/コードに置いたままでよい（最小限の集約方針）。
/// 製品名は <see cref="SmashSnapShot.Wpf.Services.AppPaths.AppName"/> を参照。
/// </summary>
public static class UiStrings
{
    /// <summary>動画ファイル選択ダイアログのフィルタ（対応拡張子）。</summary>
    public const string VideoFileFilter = "動画ファイル|*.mp4;*.mov;*.mkv;*.ts;*.m2ts;*.avi;*.webm";

    /// <summary>ショート設定プリセット(JSON)のファイルダイアログフィルタ。</summary>
    public const string ShortPresetFilter = "ショート設定 (*.json)|*.json";

    /// <summary>キャンセル操作中に表示するステータス文言。</summary>
    public const string CancelingStatus = "キャンセルしています...";
}
