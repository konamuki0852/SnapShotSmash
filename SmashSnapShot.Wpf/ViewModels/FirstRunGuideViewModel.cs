using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>初回ガイド（SCR-21）の手順。</summary>
public enum FirstRunStep
{
    FFmpeg,
    SaveRoot,
    TryImport,
}

/// <summary>
/// 初回ガイド（SCR-21）の ViewModel。FFmpeg の確認 → 試合の保存先 → 取り込みへ、を 1 手順ずつ進める。
/// 開いているのは、準備（FFmpeg・保存ルート）が済んでいないあいだだけ。「あとで設定する」で閉じても、準備が要る操作で開き直す。
/// </summary>
public sealed partial class FirstRunGuideViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;

    /// <param name="host">アプリ全体で共有するもの。</param>
    /// <param name="shell">シェル（FFmpeg の確認・閉じる・取り込み）。</param>
    /// <param name="pendingFiles">準備ができたら取り込む録画（準備の前にドロップされたもの）。</param>
    public FirstRunGuideViewModel(AppHost host, ShellViewModel shell, IReadOnlyList<string> pendingFiles)
    {
        _host = host;
        _shell = shell;
        PendingFiles = pendingFiles;
        currentStep = FirstPendingStep();
        SaveRootSuggestion = host.NeedsSaveRoot && host.SuggestSaveRoot() is { } suggestion && Directory.Exists(suggestion) ? suggestion : null;
        PickFolder = initial =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "試合の保存先を選ぶ" };
            if (Directory.Exists(initial))
            {
                dialog.InitialDirectory = initial;
            }

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        };
        OpenPath = path =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                AppLog.Warn("FirstRun.Open", ex.Message);
            }
        };
        shell.PropertyChanged += OnShellPropertyChanged;
    }

    /// <summary>フォルダを選ぶ（最初に開く場所 → 選んだフォルダ。やめたら null）。テストでは差し替える。</summary>
    internal Func<string?, string?> PickFolder { get; set; }

    /// <summary>URL を既定のアプリで開く。テストでは差し替える。</summary>
    internal Action<string> OpenPath { get; set; }

    /// <summary>準備ができたら取り込む録画。</summary>
    public IReadOnlyList<string> PendingFiles { get; }

    /// <summary>いまの手順（その手順の操作が主ボタンになる）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFFmpegCurrent), nameof(IsSaveRootCurrent), nameof(IsTryImportCurrent), nameof(IsCurrentDone), nameof(NextLabel),
        nameof(ShowChooseSaveRoot), nameof(ShowRechooseSaveRoot))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    private FirstRunStep currentStep;

    public bool IsFFmpegCurrent => CurrentStep == FirstRunStep.FFmpeg;

    public bool IsSaveRootCurrent => CurrentStep == FirstRunStep.SaveRoot;

    public bool IsTryImportCurrent => CurrentStep == FirstRunStep.TryImport;

    /// <summary>いまの手順が済んだ（「次へ」が主ボタンになる）。</summary>
    public bool IsCurrentDone => CurrentStep switch
    {
        FirstRunStep.FFmpeg => IsFFmpegDone,
        FirstRunStep.SaveRoot => IsSaveRootDone,
        _ => true,
    };

    public string NextLabel => CurrentStep == FirstRunStep.TryImport
        ? PendingFiles.Count > 0 ? $"取り込みをはじめる（{PendingFiles.Count} 件）" : "取り込み画面へ"
        : "次へ";

    // ---- ① FFmpeg（I01） ----

    public bool IsFFmpegDone => _shell.IsFFmpegAvailable == true;

    public string FFmpegText => _shell.IsFFmpegAvailable switch
    {
        true => FFmpegLocator.ResolveFFmpegFullPath() is { } path ? $"見つかりました（{path}）" : "見つかりました",
        false => "動画の処理に使う無料のソフトです。" + SetupTexts.FFmpegInstallHint,
        null => "確認しています…",
    };

    /// <summary>確かめても見つからなかったときの一文（時刻つき）。</summary>
    public string? FFmpegNotFoundText => _shell.FFmpegNotFoundText;

    [RelayCommand]
    private void OpenFFmpegDownload() => OpenPath(SetupTexts.FFmpegDownloadUrl);

    /// <summary>ffmpeg.exe を置くフォルダ（アプリのフォルダ）を開く。</summary>
    [RelayCommand]
    private void OpenAppFolder() => OpenPath(SetupTexts.AppFolder);

    [RelayCommand]
    private async Task RecheckFFmpegAsync() => await _shell.RefreshSetupStateAsync();

    // ---- ② 試合の保存先（I02） ----

    public bool IsSaveRootDone => !_host.NeedsSaveRoot;

    public string SaveRootText => IsSaveRootDone
        ? $"保存先: {_host.Settings.SaveRoot}"
        : "取り込んだ試合をここに保存します。中に「カット」「ショート」を年・月・日ごとに作って振り分けます。";

    /// <summary>v1.x の保存先から推定した候補（あれば「ここにする」で決められる）。</summary>
    public string? SaveRootSuggestion { get; }

    public bool ShowSuggestion => SaveRootSuggestion is not null && !IsSaveRootDone;

    /// <summary>「フォルダを選ぶ…」を主ボタンで出す（今の手順で、まだ決めていない）。</summary>
    public bool ShowChooseSaveRoot => IsSaveRootCurrent && !IsSaveRootDone;

    /// <summary>決めた後は控えめな「選び直す…」にする（まだ何か足りないと思わせない）。</summary>
    public bool ShowRechooseSaveRoot => IsSaveRootCurrent && IsSaveRootDone;

    /// <summary>選んだフォルダに書き込めなかった理由（ERR-13）。</summary>
    [ObservableProperty]
    private string? saveRootError;

    [RelayCommand]
    private void ChooseSaveRoot()
    {
        if (PickFolder(_host.Settings.SaveRoot ?? SaveRootSuggestion) is { } folder)
        {
            SetSaveRoot(folder);
        }
    }

    [RelayCommand]
    private void UseSuggestion()
    {
        if (SaveRootSuggestion is { } folder)
        {
            SetSaveRoot(folder);
        }
    }

    private void SetSaveRoot(string folder)
    {
        try
        {
            _host.SetSaveRoot(folder);
            SaveRootError = null;
        }
        catch (SaveRootUnavailableException ex)
        {
            var (summary, hint, _) = FriendlyError.Describe(ex);
            SaveRootError = $"{summary} {hint}".Trim();
        }

        OnPropertyChanged(nameof(IsSaveRootDone));
        OnPropertyChanged(nameof(SaveRootText));
        OnPropertyChanged(nameof(ShowSuggestion));
        OnPropertyChanged(nameof(ShowChooseSaveRoot));
        OnPropertyChanged(nameof(ShowRechooseSaveRoot));
        NotifyProgress();
        _shell.NotifySetupChanged();
    }

    // ---- 進む・閉じる（I04・I05） ----

    /// <summary>「次へ」: 次のまだの手順へ。③ では取り込み画面を開いて閉じる（準備の前にドロップされた録画があれば取り込む）。</summary>
    [RelayCommand(CanExecute = nameof(IsCurrentDone))]
    private async Task NextAsync()
    {
        if (CurrentStep != FirstRunStep.TryImport)
        {
            CurrentStep = NextPendingStep(CurrentStep);
            return;
        }

        _shell.CloseFirstRunGuide();
        if (PendingFiles.Count > 0)
        {
            await _shell.AcceptDroppedFilesAsync(PendingFiles);
        }
        else
        {
            _shell.NavigateCommand.Execute(ShellPage.Import);
        }
    }

    /// <summary>「あとで設定する」: 閉じる（準備が要る操作をしたらまた開く）。</summary>
    [RelayCommand]
    private void Later() => _shell.CloseFirstRunGuide();

    private FirstRunStep FirstPendingStep() =>
        !IsFFmpegDone ? FirstRunStep.FFmpeg : !IsSaveRootDone ? FirstRunStep.SaveRoot : FirstRunStep.TryImport;

    private FirstRunStep NextPendingStep(FirstRunStep after) =>
        after == FirstRunStep.FFmpeg && !IsSaveRootDone ? FirstRunStep.SaveRoot : FirstRunStep.TryImport;

    private void NotifyProgress()
    {
        OnPropertyChanged(nameof(IsCurrentDone));
        NextCommand.NotifyCanExecuteChanged();
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsFFmpegAvailable))
        {
            OnPropertyChanged(nameof(IsFFmpegDone));
            OnPropertyChanged(nameof(FFmpegText));
            NotifyProgress();
        }
        else if (e.PropertyName == nameof(ShellViewModel.FFmpegNotFoundText))
        {
            OnPropertyChanged(nameof(FFmpegNotFoundText));
        }
    }

    /// <summary>閉じたとき（シェルの変更を受けるのをやめる）。</summary>
    public void Detach() => _shell.PropertyChanged -= OnShellPropertyChanged;
}
