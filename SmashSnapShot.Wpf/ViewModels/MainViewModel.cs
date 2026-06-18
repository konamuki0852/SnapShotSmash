using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Resources;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>メイン画面のフェーズ（1ウィンドウを状態で切り替える）。</summary>
public enum AppPhase { SelectFile, Processing, Review, Done, Error }

/// <summary>
/// メイン画面のViewModel。ファイル選択→検出/カット/サムネのパイプライン実行→
/// 結果レビュー→保存までのフェーズ管理・進捗・キャンセル・ディスク容量チェックを担う。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    // この秒数を超えるシーンを「対戦」として自動選択する
    private const double BattleMinSeconds = 20;

    // 全体プログレスバーの各ステージ重み（開始位置, 幅）。新フローは検出＋サムネイルのみ（カットは保存時）
    private static readonly Dictionary<string, (double Start, double Width)> StageWeights = new()
    {
        ["detecting"] = (0, 70),
        ["thumbnails"] = (70, 30),
    };

    private readonly VideoProcessingService _processing = new();

    // 進捗のシーン数表示用（検出された区間の本数。現在処理中ファイル単位）
    private int _scenesDone;
    private int _scenesTotal;

    public MainViewModel()
    {
        _ = CheckFFmpegAsync();
    }

    /// <summary>進捗テキストを「シーン {完了} / {総数}」で組み立てる（検出が終わるまでは空）。</summary>
    private void UpdateProgressText()
        => ProgressTimeText = _scenesTotal > 0 ? $"シーン {_scenesDone} / {_scenesTotal}" : "";

    /// <summary>バージョン表示のツールチップ（表記の意味＋ビルド/更新日）。</summary>
    public string VersionTooltip
    {
        get
        {
            var date = "";
            try
            {
                var path = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(path))
                    date = File.GetLastWriteTime(path).ToString("yyyy-MM-dd");
            }
            catch { }
            const string fmt = "バージョン表記: Major.Minor.Fix.Debug（Debug はコード変更ごとに増えます）";
            return date.Length > 0 ? $"{fmt}\n更新日: {date}" : fmt;
        }
    }

    public string AppVersion => $"v{AppInfo.Version}";

    [ObservableProperty]
    private AppPhase phase = AppPhase.SelectFile;

    [ObservableProperty]
    private bool ffmpegMissing;

    // --- ファイル選択（複数可） ---

    /// <summary>選択された入力ファイル（フルパス）。順次処理する。</summary>
    public ObservableCollection<string> SelectedFiles { get; } = new();

    [ObservableProperty]
    private string selectedFileInfo = "";

    // 進捗の全体計算用（何ファイル目か）
    private int _fileIndex;
    private int _fileCount;

    // --- 進捗 ---

    [ObservableProperty]
    private string statusMessage = "";

    [ObservableProperty]
    private string detailMessage = "";

    [ObservableProperty]
    private double overallProgress;

    [ObservableProperty]
    private string progressTimeText = "";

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

    [ObservableProperty]
    private string errorHint = "";

    [ObservableProperty]
    private string errorDetail = "";

    private async Task CheckFFmpegAsync()
    {
        FfmpegMissing = !await FFmpegLocator.IsAvailableAsync();
    }

    // FFmpegの公式ダウンロード案内ページ（Windowsビルドへのリンクあり）
    private const string FfmpegDownloadUrl = "https://ffmpeg.org/download.html";

    /// <summary>FFmpeg入手ページをブラウザで開く。</summary>
    [RelayCommand]
    private void OpenFFmpegDownload()
    {
        try { Process.Start(new ProcessStartInfo(FfmpegDownloadUrl) { UseShellExecute = true }); } catch { }
    }

    /// <summary>このアプリのフォルダ（ffmpeg.exe/ffprobe.exe の配置先）をエクスプローラーで開く。</summary>
    [RelayCommand]
    private void OpenAppFolder()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", AppContext.BaseDirectory) { UseShellExecute = true }); } catch { }
    }

    /// <summary>ファイル追加（ダイアログ・D&amp;D共通、複数可）。重複は無視して蓄積する。</summary>
    public void SetFiles(IEnumerable<string> paths)
    {
        if (Phase != AppPhase.SelectFile) return;

        int skipped = 0;
        string? lastDir = null;
        foreach (var path in paths)
        {
            if (!VideoFileTypes.IsAllowed(path)) { skipped++; continue; }
            if (SelectedFiles.Contains(path)) continue;
            SelectedFiles.Add(path);
            lastDir = Path.GetDirectoryName(path);
        }

        if (lastDir is not null)
        {
            AppSettings.Instance.LastOpenFolder = lastDir;
            AppSettings.Instance.Save();
        }
        UpdateFileInfo(skipped);
        StartCommand.NotifyCanExecuteChanged();
    }

    private void UpdateFileInfo(int skipped = 0)
    {
        if (SelectedFiles.Count == 0)
        {
            SelectedFileInfo = skipped > 0 ? "対応していないファイル形式です。" : "";
            return;
        }
        long total = 0;
        foreach (var f in SelectedFiles)
            try { total += new FileInfo(f).Length; } catch { }
        var note = skipped > 0 ? $"（非対応 {skipped} 件を除外）" : "";
        SelectedFileInfo = $"{SelectedFiles.Count} 個のファイル / 合計 {FormatSize(total)}{note}";
    }

    [RelayCommand]
    private void ClearFiles()
    {
        if (SelectedFiles.Count > 0)
        {
            var r = System.Windows.MessageBox.Show(
                $"選択中の {SelectedFiles.Count} 件を一覧から外します。よろしいですか？\n（パソコン上のファイル自体は削除されません）",
                "ファイル一覧のクリア",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (r != System.Windows.MessageBoxResult.Yes) return;
        }
        SelectedFiles.Clear();
        UpdateFileInfo();
        StartCommand.NotifyCanExecuteChanged();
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
            Title = "録画ファイルを選択（複数可）",
            Filter = UiStrings.VideoFileFilter,
            Multiselect = true,
            // 読み込み元フォルダは保存先とは別に記憶する
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastOpenFolder) ?? ""
        };
        if (dialog.ShowDialog() == true)
            SetFiles(dialog.FileNames);
    }

    private bool CanStart() => SelectedFiles.Count > 0;

    // 実行中の処理をキャンセルするためのトークン
    private CancellationTokenSource? _cts;

    /// <summary>実行中のカット処理を中止する。</summary>
    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        StatusMessage = UiStrings.CancelingStatus;
    }

    /// <summary>
    /// 一時フォルダ（%TEMP%）の空き容量を確認する。カット結果は入力とほぼ同容量を
    /// 一時フォルダに書き出すため、不足しそうなら警告して続行可否を問う。
    /// </summary>
    private bool HasEnoughDiskSpace()
    {
        long totalInput = 0;
        foreach (var f in SelectedFiles)
        {
            try { totalInput += new FileInfo(f).Length; } catch { }
        }
        if (totalInput <= 0) return true; // サイズ不明ならチェックしない

        var required = (long)(totalInput * 1.1); // カット結果＋余裕
        try
        {
            var root = Path.GetPathRoot(Path.GetTempPath());
            if (string.IsNullOrEmpty(root)) return true;

            var free = new DriveInfo(root).AvailableFreeSpace;
            if (free >= required) return true;

            var r = System.Windows.MessageBox.Show(
                $"分割には一時フォルダ（{root}）に約 {FormatSize(required)} の空きが必要ですが、" +
                $"現在の空きは約 {FormatSize(free)} です。\n" +
                "空き容量が不足すると処理が途中で失敗することがあります。このまま続行しますか？",
                "ディスク空き容量の確認",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
            return r == System.Windows.MessageBoxResult.Yes;
        }
        catch
        {
            return true; // 空き容量を取得できない場合はブロックしない
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (SelectedFiles.Count == 0) return;
        if (!HasEnoughDiskSpace()) return;

        Phase = AppPhase.Processing;
        OverallProgress = 0;
        StatusMessage = "処理を開始しています...";
        DetailMessage = "";

        Steps.Clear();
        Steps.Add(new StepViewModel("detecting", "試合の切れ目を検出"));
        Steps.Add(new StepViewModel("thumbnails", "プレビューを生成"));

        var files = SelectedFiles.ToList();
        _fileCount = files.Count;
        var progress = new Progress<ProcessingProgress>(OnProgress);

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _scenesDone = 0;
        _scenesTotal = 0;
        ProgressTimeText = "";

        try
        {
            Scenes.Clear();
            int globalIndex = 0;
            for (_fileIndex = 0; _fileIndex < files.Count; _fileIndex++)
            {
                var input = files[_fileIndex];
                var baseFileName = SanitizeFileName(Path.GetFileNameWithoutExtension(input));
                // ファイルごとにステップ表示をリセット
                foreach (var s in Steps) { s.State = StepState.Pending; s.Detail = ""; }

                var scenes = await _processing.AnalyzeAsync(input, baseFileName, progress, ct);
                foreach (var sc in scenes)
                {
                    var vm = new SceneViewModel(globalIndex++, sc, preselected: sc.DurationSec > BattleMinSeconds);
                    vm.SelectionChanged += UpdateSelectedCount;
                    Scenes.Add(vm);
                }
            }
            UpdateSelectedCount();
            Phase = AppPhase.Review;
        }
        catch (OperationCanceledException)
        {
            // ユーザーによる中止: 作業ファイルを片付け、選択画面へ戻す（ファイル選択は保持）
            _processing.CleanupWorkDir();
            Scenes.Clear();
            StatusMessage = "";
            DetailMessage = "";
            Phase = AppPhase.SelectFile;
        }
        catch (Exception ex)
        {
            AppLog.Error("ProcessPipeline", ex);
            _processing.CleanupWorkDir();
            var (summary, hint, detail) = FriendlyError.Describe(ex);
            ErrorMessage = summary;
            ErrorHint = hint;
            ErrorDetail = detail;
            Phase = AppPhase.Error;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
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
                _scenesTotal = 0; // シーン数は検出が終わるまで不明
                StatusMessage = $"試合の切れ目を検出中... {pct:F0}%";
                DetailMessage = "動画全体をスキャンしています。動画の長さに応じて数分かかります。";
                Steps.First(s => s.Stage == "detecting").Detail = $"({pct:F0}%)";
                break;
            case "thumbnails":
                if (p.Message is not null) StatusMessage = p.Message;
                if (p is { Current: not null, Total: > 0 })
                {
                    pct = p.Current.Value * 100.0 / p.Total.Value;
                    _scenesTotal = p.Total.Value;
                    _scenesDone = p.Current.Value;
                    StatusMessage = $"シーンのプレビューを生成中... {p.Current} / {p.Total}";
                    DetailMessage = "まもなくシーン選択画面が表示されます。カットは保存時に行います。";
                    Steps.First(s => s.Stage == "thumbnails").Detail = $"({p.Current}/{p.Total})";
                }
                break;
        }

        if (_fileCount > 1)
            StatusMessage = $"ファイル {_fileIndex + 1}/{_fileCount}・{StatusMessage}";

        if (StageWeights.TryGetValue(p.Stage, out var w))
        {
            var perFile = (w.Start + w.Width * pct / 100.0) / 100.0;
            OverallProgress = _fileCount > 0
                ? (_fileIndex + perFile) / _fileCount * 100.0
                : perFile * 100.0;
            UpdateProgressText();
        }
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

    /// <summary>全シーンを選択する（多数のシーンの一括選別用）。</summary>
    [RelayCommand]
    private void SelectAll()
    {
        foreach (var s in Scenes) s.IsSelected = true;
    }

    /// <summary>全シーンの選択を解除する。</summary>
    [RelayCommand]
    private void DeselectAll()
    {
        foreach (var s in Scenes) s.IsSelected = false;
    }

    // 長い処理中（保存など）の全画面オーバーレイ
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveSelectedCommand))]
    private bool isBusy;

    [ObservableProperty]
    private string busyMessage = "";

    // 処理中オーバーレイの補足行（「次に何をするか」など）
    [ObservableProperty]
    private string busyDetail = "";

    private bool CanSaveSelected() => SelectedCount > 0 && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSaveSelected))]
    private async Task SaveSelectedAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "保存先フォルダを選択",
            // 保存先フォルダは読み込み元とは別に記憶する
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastSaveFolder)
                               ?? (SelectedFiles.Count > 0 ? Path.GetDirectoryName(SelectedFiles[0]) : null) ?? ""
        };
        if (dialog.ShowDialog() != true) return;

        var destDir = dialog.FolderName;
        AppSettings.Instance.LastSaveFolder = destDir;
        AppSettings.Instance.Save();

        // 入力ファイルごとに、選択シーンを開始順に統合した区間からカットジョブを作る
        // （連続選択は1本に統合・非選択は除外＝カット回数を削減）
        var jobs = new List<CutJob>();
        foreach (var g in Scenes.Where(s => s.IsSelected).GroupBy(s => s.Info.InputPath))
        {
            var baseName = g.First().Info.SourceName;
            var ranges = SceneRangeMerger.Merge(g.Select(s => (s.Info.StartSec, s.Info.EndSec)));
            for (int i = 0; i < ranges.Count; i++)
                jobs.Add(new CutJob(g.Key, baseName, i + 1, ranges[i].Start, ranges[i].End));
        }
        if (jobs.Count == 0) return;

        StatusMessage = "カットして保存しています...";
        BusyMessage = $"カットの準備をしています...（全 {jobs.Count} 本）";
        BusyDetail = "";
        IsBusy = true;
        try
        {
            SavedFiles.Clear();
            var progress = new Progress<CutProgress>(p =>
            {
                BusyMessage = $"{p.Step}（{p.Current} / {p.Total} 本目）：{p.CurrentName}";
                BusyDetail = p.NextName is null ? "次：これで最後です" : $"次：{p.NextName}";
            });
            var clips = await _processing.CutRangesAsync(jobs, destDir, progress);
            foreach (var c in clips)
                SavedFiles.Add(new SavedFileViewModel(c.FilePath, c.ThumbPath));

            OutputFolder = destDir;
            DoneMessage = $"選んだシーンを {clips.Count} 本に書き出しました！";
            Phase = AppPhase.Done;
            // 一時フォルダ（完了画面のサムネイル表示用）はここでは消さない
            // （リセット時のCleanupWorkDir、または起動時のTempCleanupで回収される）
        }
        catch (Exception ex)
        {
            AppLog.Error("SaveSelectedScenes", ex);
            var (summary, hint, detail) = FriendlyError.Describe(ex);
            ErrorMessage = summary;
            ErrorHint = hint;
            ErrorDetail = detail;
            Phase = AppPhase.Error;
        }
        finally
        {
            IsBusy = false;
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
            Filter = UiStrings.VideoFileFilter,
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
        SelectedFiles.Clear();
        StartCommand.NotifyCanExecuteChanged();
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
