using System.IO;
using System.Text.Json;
using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// ユーザー設定（%APPDATA%\SmashSnapShot\settings.json）。
/// 読み込み元・保存先・クリップ保存先のフォルダをそれぞれ独立して記憶する。
/// </summary>
public class AppSettings
{
    public string? LastOpenFolder { get; set; }
    public string? LastSaveFolder { get; set; }
    public string? LastClipFolder { get; set; }
    public string? LastBgmFolder { get; set; }
    public string? LastShortOutputFolder { get; set; }
    public string? LastShortPresetFolder { get; set; }

    /// <summary>ショート編集の保持パラメータ（時間トリミングを除く）</summary>
    public ShortFormSettings ShortForm { get; set; } = new();

    /// <summary>ウィンドウごとの位置・サイズ記憶（キー: "Main" / "ShortEditor" など）</summary>
    public Dictionary<string, WindowPlacement>? WindowPlacements { get; set; }

    public WindowPlacement? GetWindowPlacement(string key) =>
        WindowPlacements is not null && WindowPlacements.TryGetValue(key, out var p) ? p : null;

    public void SetWindowPlacement(string key, WindowPlacement placement)
    {
        WindowPlacements ??= new();
        WindowPlacements[key] = placement;
    }

    /// <summary>
    /// キャラ名マップのユーザー変更（既定との差分）。
    /// キー=認識文字(正規化前でも可) / 値=日本語名。値が空文字なら既定項目の削除を表す。
    /// </summary>
    public Dictionary<string, string>? FighterNameOverrides { get; set; }

    private static AppSettings? _instance;
    public static AppSettings Instance => _instance ??= Load();

    private static string SettingsPath => Path.Combine(AppPaths.AppDataDir, "settings.json");

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch
        {
            // 設定が壊れていても既定値で起動する
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 保存失敗は致命的でないため無視
        }
    }

    /// <summary>存在するフォルダのみ返す（削除済みフォルダを初期位置にしない）</summary>
    public static string? ExistingOrNull(string? folder) =>
        !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;

    /// <summary>保存済み動画を選ぶ初期フォルダ（試合の保存先→読み込み元の順）。
    /// ホームの「ショート動画化」動画選択と、編集後の「次の動画を選ぶ」で共通使用。</summary>
    public static string SavedVideoInitialDir() =>
        ExistingOrNull(Instance.LastSaveFolder) ?? ExistingOrNull(Instance.LastOpenFolder) ?? "";
}
