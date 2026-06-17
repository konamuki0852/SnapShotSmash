using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// BGM（任意）の選択と区間/音量/フェード設定。
public partial class ShortFormEditorViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BgmEnabled))]
    [NotifyPropertyChangedFor(nameof(BgmFileName))]
    private string? bgmPath;

    public bool BgmEnabled => !string.IsNullOrEmpty(BgmPath);
    public string BgmFileName => BgmPath is null ? "（未設定）" : Path.GetFileName(BgmPath);

    [ObservableProperty] private double bgmInSec;
    [ObservableProperty] private double bgmOutSec = 60;
    [ObservableProperty] private double bgmDuration;

    // BGMの開始(IN)は終了(OUT)より前に保つ（IN>=OUTだと区間が空になり不正）
    private const double BgmMinGap = 0.1;

    partial void OnBgmInSecChanged(double value)
    {
        if (BgmOutSec > 0 && value > BgmOutSec - BgmMinGap)
            BgmInSec = Math.Max(0, BgmOutSec - BgmMinGap);
    }

    partial void OnBgmOutSecChanged(double value)
    {
        if (value < BgmInSec + BgmMinGap)
            BgmOutSec = BgmInSec + BgmMinGap;
    }
    [ObservableProperty] private double bgmVolume = 0.6;
    [ObservableProperty] private double origVolume = 1.0;
    [ObservableProperty] private double bgmFadeIn = 0;
    [ObservableProperty] private double bgmFadeOut = 1.0;
    [ObservableProperty] private bool bgmLoop;

    [RelayCommand]
    private async Task SelectBgmAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "BGMファイルを選択",
            Filter = "音声ファイル|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg",
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastBgmFolder) ?? ""
        };
        if (dialog.ShowDialog() != true) return;

        BgmPath = dialog.FileName;
        var dir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrEmpty(dir))
        {
            AppSettings.Instance.LastBgmFolder = dir;
            AppSettings.Instance.Save();
        }
        BgmDuration = await _cutter.GetDurationAsync(dialog.FileName);
        BgmInSec = 0;
        BgmOutSec = BgmDuration > 0 ? BgmDuration : 60;
    }

    [RelayCommand]
    private void ClearBgm()
    {
        BgmPath = null;
        BgmDuration = 0;
    }
}
