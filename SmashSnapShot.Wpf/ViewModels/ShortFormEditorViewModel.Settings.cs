using System.IO;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Resources;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 設定の永続化（ウィンドウ開閉時の自動保存/復元）と、名前付きプリセットのファイル保存/読込。
public partial class ShortFormEditorViewModel
{
    private static TextLine CloneLine(TextLine x) => new()
    {
        Text = x.Text, FontFamily = x.FontFamily, FontSize = x.FontSize, Color = x.Color,
        StrokeColor = x.StrokeColor, StrokeThickness = x.StrokeThickness,
        Stroke2Color = x.Stroke2Color, Stroke2Thickness = x.Stroke2Thickness,
        OffsetX = x.OffsetX, OffsetY = x.OffsetY
    };

    private void ApplySettings(ShortFormSettings s)
    {
        SelectedPreset = PresetCatalog.Get(s.Preset); // ApplyPresetで既定値→以下で上書き
        StatusBarH = s.StatusBarH; TopControlsH = s.TopControlsH; TitleH = s.TitleH; BottomControlsH = s.BottomControlsH;
        TitleBandColor = s.TitleBandColor; CommentBandColor = s.CommentBandColor;
        CommentEnabled = s.CommentEnabled; MatchupEnabled = s.MatchupEnabled;
        Fps = s.Fps; UseGpu = s.UseGpu;

        TitleLines.Clear();
        foreach (var l in s.TitleLines) TitleLines.Add(CloneLine(l));
        if (TitleLines.Count == 0) TitleLines.Add(new TextLine { Text = "" });

        CommentLines.Clear();
        foreach (var l in s.CommentLines) CommentLines.Add(CloneLine(l));
        if (CommentLines.Count == 0) CommentLines.Add(new TextLine { Text = "", FontSize = 44 });

        BgmVolume = s.BgmVolume; OrigVolume = s.OrigVolume;
        BgmFadeIn = s.BgmFadeIn; BgmFadeOut = s.BgmFadeOut; BgmLoop = s.BgmLoop;
        if (!string.IsNullOrEmpty(s.BgmPath) && File.Exists(s.BgmPath))
        {
            BgmPath = s.BgmPath; BgmInSec = s.BgmInSec; BgmOutSec = s.BgmOutSec; BgmDuration = s.BgmOutSec;
        }
    }

    /// <summary>現在の全パラメータ（時間トリミングを除く）をDTOにまとめる。</summary>
    private ShortFormSettings BuildSettings() => new()
    {
        HasData = true,
        Preset = SelectedPreset.Preset,
        StatusBarH = StatusBarH, TopControlsH = TopControlsH, TitleH = TitleH, BottomControlsH = BottomControlsH,
        TitleBandColor = TitleBandColor, CommentBandColor = CommentBandColor,
        CommentEnabled = CommentEnabled, MatchupEnabled = MatchupEnabled,
        Fps = Fps, UseGpu = UseGpu,
        TitleLines = TitleLines.Select(CloneLine).ToList(),
        CommentLines = CommentLines.Select(CloneLine).ToList(),
        BgmPath = BgmPath, BgmInSec = BgmInSec, BgmOutSec = BgmOutSec,
        BgmVolume = BgmVolume, OrigVolume = OrigVolume,
        BgmFadeIn = BgmFadeIn, BgmFadeOut = BgmFadeOut, BgmLoop = BgmLoop
    };

    /// <summary>時間トリミング以外の設定を保存する（ウィンドウを閉じるときに呼ぶ）</summary>
    public void SaveSettings()
    {
        AppSettings.Instance.ShortForm = BuildSettings();
        AppSettings.Instance.Save();
    }

    // ===== 名前付きプリセット（全パラメータをファイルに保存/読込） =====
    private static string PresetDir()
    {
        var last = AppSettings.ExistingOrNull(AppSettings.Instance.LastShortPresetFolder);
        if (last is not null) return last;
        var def = Path.Combine(AppPaths.AppDataDir, "presets");
        Directory.CreateDirectory(def);
        return def;
    }

    [RelayCommand]
    private void SavePreset()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "ショートの設定をファイルに保存",
            Filter = UiStrings.ShortPresetFilter,
            FileName = "myshort.json",
            InitialDirectory = PresetDir()
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(
                BuildSettings(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dialog.FileName, json);
            RememberPresetFolder(dialog.FileName);
            ShowToast("設定をファイルに保存しました");
        }
        catch (Exception ex)
        {
            AppLog.Error("SavePreset", ex);
            System.Windows.MessageBox.Show($"保存に失敗しました: {ex.Message}", "設定の保存",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void LoadPreset()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "ショートの設定をファイルから読み込む",
            Filter = UiStrings.ShortPresetFilter,
            InitialDirectory = PresetDir()
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<ShortFormSettings>(File.ReadAllText(dialog.FileName));
            if (s is null) throw new InvalidOperationException("内容を読み取れませんでした。");
            ApplySettings(s);
            RememberPresetFolder(dialog.FileName);
            ShowToast("設定をファイルから読み込みました");
        }
        catch (Exception ex)
        {
            AppLog.Error("LoadPreset", ex);
            System.Windows.MessageBox.Show($"読み込みに失敗しました: {ex.Message}", "設定の読み込み",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    private static void RememberPresetFolder(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(dir)) return;
        AppSettings.Instance.LastShortPresetFolder = dir;
        AppSettings.Instance.Save();
    }
}
