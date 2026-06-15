using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf.ViewModels;

public enum AppPhase { SelectFile, Processing, Review, Done, Error }

public partial class MainViewModel : ObservableObject
{
    // この秒数を超えるシーンを「対戦」として自動選択する
    private const double BattleMinSeconds = 20;

    private static readonly HashSet<string> AllowedExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".mkv", ".ts", ".m2ts", ".avi", ".webm" };

    // 全体プログレスバーの各ステージ重み（開始位置, 幅）
    private static readonly Dictionary<string, (double Start, double Width)> StageWeights = new()
    {
        ["detecting"] = (0, 60),
        ["cutting"] = (60, 25),
        ["thumbnails"] = (85, 15),
    };

    private readonly VideoProcessingService _processing = new();

    public MainViewModel()
    {
        _ = CheckFFmpegAsync();
    }

    public string AppVersion => $"v{AppInfo.Version}";

    [ObservableProperty]
    private AppPhase phase = AppPhase.SelectFile;

    [ObservableProperty]
    private bool ffmpegMissing;

    // --- ファイル選択 ---

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string? selectedFilePath;

    [ObservableProperty]
    private string selectedFileInfo = "";

    // --- 進捗 ---

    [ObservableProperty]
    private string statusMessage = "";

    [ObservableProperty]
    private string detailMessage = "";

    [ObservableProperty]
    private double overallProgress;

    public ObservableCollection<StepViewModel> Steps { get; } = new();

    // --- レビュー ---

    public ObservableCollection<SceneViewModel> Scenes { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedCountText))]
    [NotifyCanExecuteChangedFor(nameof(SaveSelectedCommand))]
    private int selectedCount;

    public string SelectedCountText => $"{SelectedCount} 件選択中";

    // --- 完了 ---

    [ObservableProperty]
    private string doneMessage = "";

    [ObservableProperty]
    private string? outputFolder;

    public ObservableCollection<SavedFileViewModel> SavedFiles { get; } = new();

    // --- エラー ---

    [ObservableProperty]
    private string errorMessage = "";

    private async Task CheckFFmpegAsync()
    {
        FfmpegMissing = !await FFmpegLocator.IsAvailableAsync();
    }

    /// <summary>ファイル選択（ダイアログ・D&D共通）</summary>
    public void SetFile(string path)
    {
        if (Phase != AppPhase.SelectFile) return;

        var ext = Path.GetExtension(path);
        if (!AllowedExtensions.Contains(ext))
        {
            SelectedFilePath = null;
            SelectedFileInfo = $"対応していないファイル形式です（対応: {string.Join(", ", AllowedExtensions)}）";
            return;
        }

        SelectedFilePath = path;
        var size = new FileInfo(path).Length;
        SelectedFileInfo = $"{Path.GetFileName(path)} ({FormatSize(size)})";

        // 次回の読み込みダイアログの初期位置として記憶（D&Dでも更新）
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            AppSettings.Instance.LastOpenFolder = dir;
            AppSettings.Instance.Save();
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):F1} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):F1} MB",
        _ => $"{bytes / 1024.0:F0} KB"
    };

    [RelayCommand]
    private void SelectFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "録画ファイルを選択",
            Filter = "動画ファイル|*.mp4;*.mov;*.mkv;*.ts;*.m2ts;*.avi;*.webm",
            // 読み込み元フォルダは保存先とは別に記憶する
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastOpenFolder) ?? ""
        };
        if (dialog.ShowDialog() == true)
            SetFile(dialog.FileName);
    }

    private bool CanStart() => SelectedFilePath is not null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (SelectedFilePath is null) return;

        Phase = AppPhase.Processing;
        OverallProgress = 0;
        StatusMessage = "処理を開始しています...";
        DetailMessage = "";

        Steps.Clear();
        Steps.Add(new StepViewModel("detecting", "試合の切れ目を検出"));
        Steps.Add(new StepViewModel("cutting", "シーンごとにカット"));
        Steps.Add(new StepViewModel("thumbnails", "プレビューを生成"));

        var baseFileName = SanitizeFileName(Path.GetFileNameWithoutExtension(SelectedFilePath));
        var progress = new Progress<ProcessingProgress>(OnProgress);

        try
        {
            var scenes = await _processing.ProcessAsync(SelectedFilePath, baseFileName, progress);

            Scenes.Clear();
            for (int i = 0; i < scenes.Count; i++)
            {
                var vm = new SceneViewModel(i, scenes[i], preselected: scenes[i].DurationSec > BattleMinSeconds);
                vm.SelectionChanged += UpdateSelectedCount;
                Scenes.Add(vm);
            }
            UpdateSelectedCount();
            Phase = AppPhase.Review;
        }
        catch (Exception ex)
        {
            _processing.CleanupWorkDir();
            ErrorMessage = ex.Message;
            Phase = AppPhase.Error;
        }
    }

    private void OnProgress(ProcessingProgress p)
    {
        foreach (var step in Steps)
        {
            if (step.Stage == p.Stage)
                step.State = StepState.Active;
            else if (step.State == StepState.Active)
                step.State = StepState.Done;
        }

        double pct = 0;
        switch (p.Stage)
        {
            case "detecting":
                pct = p.Percent ?? 0;
                StatusMessage = $"試合の切れ目を検出中... {pct:F0}%";
                DetailMessage = "動画全体をスキャンしています。動画の長さに応じて数分かかります。";
                Steps.First(s => s.Stage == "detecting").Detail = $"({pct:F0}%)";
                break;
            case "cutting":
                if (p.Message is not null) StatusMessage = p.Message;
                if (p is { Current: > 0, Total: > 0 })
                {
                    pct = p.Current.Value * 100.0 / p.Total.Value;
                    StatusMessage = $"シーンごとにカット中... {p.Current} / {p.Total} シーン";
                    DetailMessage = "再エンコードなしの高速カットです。";
                    Steps.First(s => s.Stage == "cutting").Detail = $"({p.Current}/{p.Total})";
                }
                break;
            case "thumbnails":
                if (p.Message is not null) StatusMessage = p.Message;
                if (p is { Current: not null, Total: > 0 })
                {
                    pct = p.Current.Value * 100.0 / p.Total.Value;
                    DetailMessage = "まもなくシーン選択画面が表示されます。";
                    Steps.First(s => s.Stage == "thumbnails").Detail = $"({p.Current}/{p.Total})";
                }
                break;
        }

        if (StageWeights.TryGetValue(p.Stage, out var w))
            OverallProgress = w.Start + w.Width * pct / 100.0;
    }

    /// <summary>出力ファイル名に使う元ファイル名部分を無害化する</summary>
    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray())
            .TrimStart('-', '.', ' ').Trim();
        if (cleaned.Length > 60) cleaned = cleaned[..60];
        return string.IsNullOrWhiteSpace(cleaned) ? "video" : cleaned;
    }

    private void UpdateSelectedCount() => SelectedCount = Scenes.Count(s => s.IsSelected);

    private bool CanSaveSelected() => SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanSaveSelected))]
    private async Task SaveSelectedAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "保存先フォルダを選択",
            // 保存先フォルダは読み込み元とは別に記憶する
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastSaveFolder)
                               ?? Path.GetDirectoryName(SelectedFilePath) ?? ""
        };
        if (dialog.ShowDialog() != true) return;

        var destDir = dialog.FolderName;
        AppSettings.Instance.LastSaveFolder = destDir;
        AppSettings.Instance.Save();
        var selected = Scenes.Where(s => s.IsSelected).ToList();

        StatusMessage = "保存しています...";
        try
        {
            SavedFiles.Clear();
            await Task.Run(() =>
            {
                foreach (var scene in selected)
                {
                    var dest = Path.Combine(destDir, Path.GetFileName(scene.Info.FilePath));
                    File.Copy(scene.Info.FilePath, dest, overwrite: true);
                    App.Current.Dispatcher.Invoke(() =>
                        SavedFiles.Add(new SavedFileViewModel(dest, scene.Info.ThumbPath)));
                }
            });

            OutputFolder = destDir;
            DoneMessage = $"選んだ {selected.Count} 試合を保存しました！";
            Phase = AppPhase.Done;
            // 一時フォルダは完了画面のサムネイル表示に使うため、ここでは削除しない
            // （リセット時のCleanupWorkDir、または起動時のTempCleanupで回収される）
        }
        catch (Exception ex)
        {
            ErrorMessage = $"保存中にエラーが発生しました: {ex.Message}";
            Phase = AppPhase.Error;
        }
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        if (OutputFolder is null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", OutputFolder) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenClipEditor(string filePath)
    {
        if (!File.Exists(filePath)) return;
        var window = new ClipEditorWindow(filePath);
        window.Show();
    }

    [RelayCommand]
    private void OpenShortForm(string filePath)
    {
        if (!File.Exists(filePath)) return;
        var window = new ShortFormEditorWindow(filePath);
        window.Show();
    }

    /// <summary>保存済み動画を選んだ初期フォルダ（試合の保存先→読み込み元の順で優先）</summary>
    private static string PickInitialDir() =>
        AppSettings.ExistingOrNull(AppSettings.Instance.LastSaveFolder)
        ?? AppSettings.ExistingOrNull(AppSettings.Instance.LastOpenFolder) ?? "";

    private static string? PickSavedVideo(string title)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = "動画ファイル|*.mp4;*.mov;*.mkv;*.ts;*.m2ts;*.avi;*.webm",
            InitialDirectory = PickInitialDir()
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    // Home画面から: 再起動後でも保存済み動画を直接ショート化/クリップ編集できる
    [RelayCommand]
    private void OpenShortFormFromFile()
    {
        if (PickSavedVideo("ショート動画化する動画を選択") is { } path)
            new ShortFormEditorWindow(path).Show();
    }

    [RelayCommand]
    private void OpenClipFromFile()
    {
        if (PickSavedVideo("X用にカット編集する動画を選択") is { } path)
            new ClipEditorWindow(path).Show();
    }

    [RelayCommand]
    private void Reset()
    {
        _processing.CleanupWorkDir();
        SelectedFilePath = null;
        SelectedFileInfo = "";
        OverallProgress = 0;
        StatusMessage = "";
        DetailMessage = "";
        Steps.Clear();
        Scenes.Clear();
        SavedFiles.Clear();
        SelectedCount = 0;
        OutputFolder = null;
        ErrorMessage = "";
        Phase = AppPhase.SelectFile;
    }
}
