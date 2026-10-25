using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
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
    private readonly VideoProcessingService _processing = new();
    private readonly GspExtractionService _gsp = new();
    private readonly WinLoseDetectorService _winLose = new();

    public MainViewModel()
    {
        // 遅延保存: 変更が止まって 400ms 後に settings.json へ1回だけ書き込む
        _settingsSaveTimer.Tick += (_, _) => { _settingsSaveTimer.Stop(); AppSettings.Instance.Save(); };
        _ = CheckFFmpegAsync();
    }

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

    /// <summary>現在選択中のタブ（0=動画分割 / 1=ショート化 / 2=ファイル管理）。View の TabControl と双方向束縛。</summary>
    [ObservableProperty]
    private int selectedTabIndex;

    [ObservableProperty]
    private bool ffmpegMissing;

    // --- 検出パラメータ（無音しきい値・UI で可変・設定に永続化） ---

    private const int MinSilenceDb = -90;
    private const int MaxSilenceDb = -20;

    /// <summary>無音しきい値の下限（dB）。負に大きいほど厳しい（真の無音だけ拾う）。</summary>
    public int MinSilenceThresholdDb => MinSilenceDb;

    /// <summary>無音しきい値の上限（dB）。0 に近いほど緩い（小さな音も無音扱い）。</summary>
    public int MaxSilenceThresholdDb => MaxSilenceDb;

    // スライダードラッグで settings.json への書き込みが多発しないよう、少し遅延して1回だけ保存する（しきい値・継続時間で共用）
    private readonly DispatcherTimer _settingsSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private int silenceThresholdDb = Math.Clamp(AppSettings.Instance.SilenceThresholdDb, MinSilenceDb, MaxSilenceDb);

    /// <summary>
    /// 無音とみなす音量しきい値（dB）。試合の切れ目検出（silencedetect）に渡す。
    /// 既定 -72。負に大きいほど厳しく真の無音だけを拾い、0 に近いほど小さな音も無音扱いにする。範囲内にクランプし、
    /// 変更は設定（settings.json）に永続化する（次回起動時に復元）。
    /// </summary>
    public int SilenceThresholdDb
    {
        get => silenceThresholdDb;
        set
        {
            if (SetProperty(ref silenceThresholdDb, Math.Clamp(value, MinSilenceDb, MaxSilenceDb)))
            {
                AppSettings.Instance.SilenceThresholdDb = silenceThresholdDb; // 即座にメモリへ（保存はまとめて）
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
            }
        }
    }

    // --- 検出パラメータ（無音継続の下限・ミリ秒指定・UI で可変・設定に永続化） ---

    private const int MinHoldMs = 0;
    private const int MaxHoldMs = 2000;

    /// <summary>無音継続の下限（ミリ秒）の最小。0 は足切りなし（すべての無音を切れ目候補にする）。</summary>
    public int MinSilenceHoldMs => MinHoldMs;

    /// <summary>無音継続の下限（ミリ秒）の最大。</summary>
    public int MaxSilenceHoldMs => MaxHoldMs;

    private int silenceHoldMs = Math.Clamp(AppSettings.Instance.SilenceHoldMs, MinHoldMs, MaxHoldMs);

    /// <summary>
    /// 切れ目とみなす無音の継続下限（ミリ秒）。試合の切れ目検出に渡す。既定 500。
    /// 処理時はこの動画のフレーム数へ最も近い値に切り上げて秒に換算する。大きいほど短い暗転で切らず（過剰な細切れを抑制）、
    /// 0 は足切りなし。範囲内にクランプし、変更は設定（settings.json）に永続化する（次回起動時に復元）。
    /// </summary>
    public int SilenceHoldMs
    {
        get => silenceHoldMs;
        set
        {
            if (SetProperty(ref silenceHoldMs, Math.Clamp(value, MinHoldMs, MaxHoldMs)))
            {
                AppSettings.Instance.SilenceHoldMs = silenceHoldMs; // 即座にメモリへ（保存はまとめて）
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
            }
        }
    }

    // --- 選別パラメータ（対戦とみなす最短秒数・UI で可変・設定に永続化） ---

    private const int MinBattleSec = 5;
    private const int MaxBattleSec = 120;

    /// <summary>対戦とみなす最短秒数の最小。</summary>
    public int MinBattleMinSeconds => MinBattleSec;

    /// <summary>対戦とみなす最短秒数の最大。</summary>
    public int MaxBattleMinSeconds => MaxBattleSec;

    private int battleMinSeconds = Math.Clamp(AppSettings.Instance.BattleMinSeconds, MinBattleSec, MaxBattleSec);

    /// <summary>
    /// この秒数を超えるシーンをレビュー画面で「対戦」として自動選択する下限（秒）。既定 20。
    /// キャラ選択・待機所などの短いシーンを外すための目安。範囲内にクランプし、変更は設定（settings.json）に永続化する
    /// （次回起動時に復元。カット処理の開始時に読み取って事前選択に使う）。
    /// </summary>
    public int BattleMinSeconds
    {
        get => battleMinSeconds;
        set
        {
            if (SetProperty(ref battleMinSeconds, Math.Clamp(value, MinBattleSec, MaxBattleSec)))
            {
                OnPropertyChanged(nameof(BattleSelectionHint));
                AppSettings.Instance.BattleMinSeconds = battleMinSeconds; // 即座にメモリへ（保存はまとめて）
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
            }
        }
    }

    /// <summary>レビュー画面の案内文（自動選択の下限秒数を反映）。</summary>
    public string BattleSelectionHint =>
        $"{BattleMinSeconds}秒を超えるシーンを「対戦」として自動選択済みです。キャラ選択や待機所が混ざっていたらチェックを外してください。";

    // --- 合わせ技パラメータ（試合冒頭の暗転走査秒数・UI で可変・設定に永続化） ---

    private const int MinBlackScanSec = 5;
    private const int MaxBlackScanSec = 120;

    /// <summary>暗転走査秒数の最小（0＝無効）。</summary>
    public int MinBlackScanSeconds => MinBlackScanSec;

    /// <summary>暗転走査秒数の最大。</summary>
    public int MaxBlackScanSeconds => MaxBlackScanSec;

    private int blackScanSeconds = Math.Clamp(AppSettings.Instance.BlackScanSeconds, MinBlackScanSec, MaxBlackScanSec);

    /// <summary>
    /// 試合シーン冒頭を暗転（映像）で全数走査する秒数。無音がほぼ無い短い暗転を補助的に拾う（無音検出との合わせ技）。
    /// 既定 40、0 で無効。範囲内にクランプし、変更は設定（settings.json）に永続化する（次回起動時に復元）。
    /// </summary>
    public int BlackScanSeconds
    {
        get => blackScanSeconds;
        set
        {
            if (SetProperty(ref blackScanSeconds, Math.Clamp(value, MinBlackScanSec, MaxBlackScanSec)))
            {
                AppSettings.Instance.BlackScanSeconds = blackScanSeconds; // 即座にメモリへ（保存はまとめて）
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
            }
        }
    }

    // --- 暗転パラメータ（暗転とみなす最小継続 ms・UI で可変・設定に永続化） ---

    private const int MinBlackHold = 10;
    private const int MaxBlackHold = 1000;

    /// <summary>暗転継続の下限（ミリ秒）の最小。</summary>
    public int MinBlackHoldMs => MinBlackHold;

    /// <summary>暗転継続の下限（ミリ秒）の最大。</summary>
    public int MaxBlackHoldMs => MaxBlackHold;

    private int blackHoldMs = Math.Clamp(AppSettings.Instance.BlackHoldMs, MinBlackHold, MaxBlackHold);

    /// <summary>
    /// 暗転とみなす最小継続（ミリ秒）。blackdetect の d= に秒換算して渡す。既定 50。小さいほど短い暗転も拾い、
    /// 大きいほど確実な暗転のみに絞る。範囲内にクランプし、変更は設定（settings.json）に永続化する（次回起動時に復元）。
    /// </summary>
    public int BlackHoldMs
    {
        get => blackHoldMs;
        set
        {
            if (SetProperty(ref blackHoldMs, Math.Clamp(value, MinBlackHold, MaxBlackHold)))
            {
                AppSettings.Instance.BlackHoldMs = blackHoldMs; // 即座にメモリへ（保存はまとめて）
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
            }
        }
    }

    // --- 検出方式の有効/無効（無音検出・暗転検出。少なくとも一方が有効でないとカット開始不可） ---

    private bool silenceEnabled = AppSettings.Instance.SilenceEnabled;

    /// <summary>無音検出を有効にするか。変更は永続化し、カット開始ボタンの活性を切り替える。</summary>
    public bool SilenceEnabled
    {
        get => silenceEnabled;
        set
        {
            if (SetProperty(ref silenceEnabled, value))
            {
                AppSettings.Instance.SilenceEnabled = value;
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
                StartCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private bool blackEnabled = AppSettings.Instance.BlackEnabled;

    /// <summary>暗転（映像）検出を有効にするか。変更は永続化し、カット開始ボタンの活性を切り替える。</summary>
    public bool BlackEnabled
    {
        get => blackEnabled;
        set
        {
            if (SetProperty(ref blackEnabled, value))
            {
                AppSettings.Instance.BlackEnabled = value;
                _settingsSaveTimer.Stop();
                _settingsSaveTimer.Start();
                StartCommand.NotifyCanExecuteChanged();
            }
        }
    }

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

    private bool CanStart() => SelectedFiles.Count > 0 && (SilenceEnabled || BlackEnabled);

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
        StatusMessage = "処理を開始しています...";
        DetailMessage = "";

        Steps.Clear();
        Steps.Add(new StepViewModel("scan", "切れ目を走査"));
        Steps.Add(new StepViewModel("refine", "切れ目を精密検出"));
        Steps.Add(new StepViewModel("thumbnails", "プレビューを生成"));

        var files = SelectedFiles.ToList();
        _fileCount = files.Count;
        var progress = new Progress<ProcessingProgress>(OnProgress);

        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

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

                // 重い処理(検出・サムネ生成)はUIスレッドを塞がないようバックグラウンドで実行する。
                // 進捗(progress)はUIスレッドへ自動マーシャルされ、結果のScenes追加は await 後にUIスレッドで行う。
                var useSilence = SilenceEnabled;
                var useBlack = BlackEnabled;
                var noiseDb = SilenceThresholdDb;
                var holdMs = SilenceHoldMs;
                var battleSec = BattleMinSeconds;
                var blackScanSec = BlackScanSeconds;
                var blackHold = BlackHoldMs;
                var scenes = await Task.Run(() => _processing.AnalyzeAsync(input, baseFileName, useSilence, useBlack, noiseDb, holdMs, battleSec, blackScanSec, blackHold, progress, ct), ct);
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
        // ステージごとに状態を更新。実行中→次へ移ったステップは完了（バーは100%）にする。
        foreach (var step in Steps)
        {
            if (step.Stage == p.Stage)
                step.State = StepState.Active;
            else if (step.State == StepState.Active)
            {
                step.State = StepState.Done;
                step.Progress = 100;
            }
        }

        var active = Steps.FirstOrDefault(s => s.Stage == p.Stage);
        switch (p.Stage)
        {
            case "scan":
                var sp = p.Percent ?? 0;
                StatusMessage = "動画を走査しています...";
                DetailMessage = "暗転の候補を探しています。";
                if (active is not null) { active.Progress = sp; active.Detail = $"{sp}%"; }
                break;
            case "refine":
                var rp = p.Percent ?? 0;
                StatusMessage = "切れ目を精密に検出しています...";
                DetailMessage = "候補ごとに境界を確定しています。";
                if (active is not null) { active.Progress = rp; active.Detail = $"{rp}%"; }
                break;
            case "thumbnails":
                if (p is { Current: not null, Total: > 0 })
                {
                    StatusMessage = "シーンのプレビューを生成中...";
                    DetailMessage = "まもなくシーン選択画面が表示されます。カットは保存時に行います。";
                    if (active is not null)
                    {
                        active.Progress = p.Current.Value * 100.0 / p.Total.Value;
                        active.Detail = $"{p.Current} / {p.Total}";
                    }
                }
                break;
        }

        if (_fileCount > 1)
            StatusMessage = $"ファイル {_fileIndex + 1}/{_fileCount}・{StatusMessage}";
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

        // 全シーンのスナップショット（UIスレッドで取得）。試合判定は自動（一定長以上）。
        var sceneSnapshot = Scenes
            .Select(s => new SceneShot(s.Info, s.Info.DurationSec > BattleMinSeconds, s.IsSelected))
            .ToList();
        if (!sceneSnapshot.Any(s => s.IsSelected)) return;

        StatusMessage = "カットして保存しています...";
        BusyMessage = "分割の準備をしています...";
        BusyDetail = "";
        IsBusy = true;
        try
        {
            SavedFiles.Clear();
            var gspStatus = new Progress<string>(m => { BusyMessage = m; BusyDetail = ""; });
            var progress = new Progress<CutProgress>(p =>
            {
                BusyMessage = $"{p.Step}（{p.Current} / {p.Total} 本目）：{p.CurrentName}";
                BusyDetail = p.NextName is null ? "次：これで最後です" : $"次：{p.NextName}";
            });
            // 分割手順: ①非試合シーンから世界戦闘力を検出（都度更新・未検出は前の値を流用）しつつ
            //          選択シーンのカットジョブを作る → ②カット。いずれもバックグラウンドで実行。
            var clips = await Task.Run(async () =>
            {
                var jobs = await BuildJobsWithGspAsync(sceneSnapshot, gspStatus);
                return await _processing.CutRangesAsync(jobs, destDir, progress);
            });
            foreach (var c in clips)
            {
                SavedFiles.Add(new SavedFileViewModel(c.FilePath, c.ThumbPath));
                // 作成ファイルとして登録（ファイル管理画面 SCR-08 で一覧する）。勝敗（FN-22）も登録に設定する
                ManagedFileRegistry.Upsert(AppSettings.Instance.ManagedFiles, c.FilePath, ManagedFileKinds.Cut, c.WinLose);
                // 既に生成済みのサムネを、ファイル管理用の軽量サムネとして永続保存する（都度抽出を避ける）
                if (!string.IsNullOrEmpty(c.ThumbPath))
                    ManagedThumbnailPaths.TryPersist(c.FilePath, c.ThumbPath);
            }
            AppSettings.Instance.Save();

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

    /// <summary>保存対象を選ぶための、UIスレッドで取得したシーンのスナップショット。</summary>
    private sealed record SceneShot(SceneInfo Info, bool IsBattle, bool IsSelected);

    /// <summary>
    /// 選択シーンからカットジョブを作る（分割手順の一部）。時系列順に、
    /// 試合判定されていないシーンだけ世界戦闘力（GSP）を検出し、検出できたら「現在の GSP」を更新
    /// （検出できなければ前の値を流用）、各試合ファイルにその時点の GSP を割り当てる。
    /// </summary>
    private async Task<List<CutJob>> BuildJobsWithGspAsync(
        IReadOnlyList<SceneShot> scenes, IProgress<string>? gspStatus)
    {
        var jobs = new List<CutJob>();
        foreach (var g in scenes.GroupBy(s => s.Info.InputPath))
        {
            var ordered = g.OrderBy(s => s.Info.StartSec).ToList();
            var lastSelected = ordered.FindLastIndex(s => s.IsSelected);
            if (lastSelected < 0) continue;
            var toScan = ordered.Take(lastSelected + 1).Count(s => !s.IsBattle);
            var baseName = ordered[0].Info.SourceName;
            long? currentGsp = null;
            int matchIndex = 0, scanned = 0;

            for (int i = 0; i <= lastSelected; i++)
            {
                var sc = ordered[i];
                // 試合判定されていないシーンだけ GSP 検出（最後の選択シーンより後は不要）
                if (!sc.IsBattle)
                {
                    gspStatus?.Report($"世界戦闘力を検出しています...（{++scanned} / {toScan}）");
                    var detected = await _gsp.DetectGspInRangeAsync(sc.Info.InputPath, sc.Info.StartSec, sc.Info.EndSec);
                    if (detected is long gv)
                    {
                        currentGsp = gv; // 検出できたら更新。できなければ前の値を流用（何もしない）
                    }
                }

                if (sc.IsSelected)
                {
                    // 各試合シーンの末尾から勝敗を判定（PRC-14）してジョブに付与する（出力名の _W/_L・登録に反映）。
                    gspStatus?.Report($"勝敗を判定しています...（試合 {matchIndex + 1}）");
                    var outcome = await _winLose.DetectOutcomeInRangeAsync(sc.Info.InputPath, sc.Info.StartSec, sc.Info.EndSec);
                    jobs.Add(new CutJob(sc.Info.InputPath, baseName, ++matchIndex,
                        sc.Info.StartSec, sc.Info.EndSec, currentGsp, WinLoseParsing.ToToken(outcome)));
                }
            }
        }
        return jobs;
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        if (OutputFolder is null) return;
        Process.Start(new ProcessStartInfo("explorer.exe", OutputFolder) { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenShortForm(string filePath)
    {
        if (!File.Exists(filePath)) return;
        NavigateToShortForm(filePath);
    }

    /// <summary>ショート動画化ビューへの画面内遷移（実体はメインウィンドウが持つ）。</summary>
    private static void NavigateToShortForm(string filePath)
    {
        if (System.Windows.Application.Current.MainWindow is MainWindow main)
            main.NavigateToShortForm(filePath);
    }

    // 動画分割タブの「ショート動画化」: ショート化タブへ移動する（動画選択はタブ内で行う）
    [RelayCommand]
    private void ShowShortFormTab() => SelectedTabIndex = 1;

    // レビュー画面から: 保存せずにホームへ戻る。検出結果（シーン・サムネ）を破棄するため確認を挟む
    [RelayCommand]
    private void BackToHomeFromReview()
    {
        var r = System.Windows.MessageBox.Show(
            "動画を保存せずにホーム画面へ戻ります。検出した対戦シーンは破棄されます。よろしいですか？\n（元の録画ファイルは削除されません）",
            "ホーム画面に戻る",
            System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (r != System.Windows.MessageBoxResult.Yes) return;

        Reset();
    }

    [RelayCommand]
    private void Reset()
    {
        _processing.CleanupWorkDir();
        SelectedFiles.Clear();
        StartCommand.NotifyCanExecuteChanged();
        SelectedFileInfo = "";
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
