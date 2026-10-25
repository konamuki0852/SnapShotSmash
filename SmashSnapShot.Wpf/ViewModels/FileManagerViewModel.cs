using System.Collections;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>サムネイル表示サイズ（大中小）。</summary>
public enum ThumbnailSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// ファイル管理画面（SCR-08）の ViewModel。作成ファイル登録（ENT-06）を読み、1 行 1 ファイルで一覧する。
/// 更新日・サイズは即時、動画時間・サムネはバックグラウンドで埋める。列ソートとサムネサイズ切替に対応。
/// </summary>
public partial class FileManagerViewModel : ObservableObject
{
    private readonly VideoCutterService _cutter = new();
    private readonly GspExtractionService _gsp = new();
    private readonly WinLoseDetectorService _winLose = new();
    private readonly string _kind;
    private ManagedFileColumn _sortColumn = ManagedFileColumn.Modified;
    private bool _sortAscending;
    private CancellationTokenSource? _gspCts;
    private CancellationTokenSource? _winLoseCts;

    /// <param name="kind">表示する種別（<see cref="ManagedFileKinds.Cut"/> / <see cref="ManagedFileKinds.Short"/>）。</param>
    public FileManagerViewModel(string kind) => _kind = kind;

    /// <summary>画面タイトル（種別ごと）。</summary>
    public string Title => _kind == ManagedFileKinds.Short ? "ショート化動画" : "カット動画";

    /// <summary>この一覧がショート（アップロード済み列を出す）か。</summary>
    public bool IsShortList => _kind == ManagedFileKinds.Short;

    /// <summary>一覧（1 行＝1 ファイル）。</summary>
    public ObservableCollection<ManagedFileViewModel> Files { get; } = [];

    [ObservableProperty]
    private bool isEmpty;

    /// <summary>選択中の行数（GSP 抽出・勝敗判定の活性条件。View の SelectionChanged から更新される）。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractGspCommand))]
    [NotifyCanExecuteChangedFor(nameof(DetectWinLoseCommand))]
    private int selectedCount;

    /// <summary>GSP 抽出の進捗表示（n/m）。空なら非表示。</summary>
    [ObservableProperty]
    private string gspStatus = "";

    /// <summary>GSP 抽出の実行中か（多重実行の防止）。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractGspCommand))]
    [NotifyCanExecuteChangedFor(nameof(DetectWinLoseCommand))]
    private bool gspRunning;

    /// <summary>勝敗判定の進捗表示（n/m）。空なら非表示。</summary>
    [ObservableProperty]
    private string winLoseStatus = "";

    /// <summary>勝敗判定の実行中か（多重実行の防止）。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractGspCommand))]
    [NotifyCanExecuteChangedFor(nameof(DetectWinLoseCommand))]
    private bool winLoseRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbPixels))]
    [NotifyPropertyChangedFor(nameof(ThumbnailSizeIndex))]
    private ThumbnailSize thumbnailSize = ThumbnailSize.Medium;

    /// <summary>
    /// サムネサイズを 0=小 / 1=中 / 2=大 のインデックスで扱う（MaterialSegmentedButton の SelectedIndex 双方向束縛用）。
    /// 選択なし（-1）は無視する。
    /// </summary>
    public int ThumbnailSizeIndex
    {
        get => (int)ThumbnailSize;
        set
        {
            if (value >= 0)
            {
                ThumbnailSize = (ThumbnailSize)value;
            }
        }
    }

    /// <summary>サムネの表示ピクセル（大中小）。行高もこれに連動させる。</summary>
    public double ThumbPixels => ThumbnailSize switch
    {
        ThumbnailSize.Small => 48,
        ThumbnailSize.Large => 160,
        _ => 96,
    };

    /// <summary>一覧を読み込む。実体のある登録だけを対象にし、メタは順次埋める。</summary>
    public async Task LoadAsync()
    {
        Files.Clear();

        var loaded = new List<ManagedFileViewModel>();
        foreach (var entry in AppSettings.Instance.ManagedFiles.Where(e => e.Kind == _kind))
        {
            if (!File.Exists(entry.Path))
            {
                continue;
            }

            var vm = new ManagedFileViewModel(entry) { UploadedChanged = OnUploadedChanged };
            try
            {
                var info = new FileInfo(entry.Path);
                vm.SizeBytes = info.Length;
                vm.LastWriteTime = info.LastWriteTime;
            }
            catch
            {
                // 取得失敗は空表示のまま
            }

            loaded.Add(vm);
        }

        foreach (var vm in ManagedFileSorter.Sort(loaded, _sortColumn, _sortAscending))
        {
            Files.Add(vm);
        }

        IsEmpty = Files.Count == 0;

        // 動画時間・サムネは UI を塞がないよう別スレッドで（スカラープロパティ更新は WPF が UI へ反映）
        var targets = Files.ToList();
        await Task.Run(() => PopulateMetaAsync(targets));
    }

    // 動画作成時（カット保存・ショート書き出し）に永続サムネが既に保存されているはずなので、
    // ここでは基本その画像を読むだけ（動画本体からの抽出は行わない＝表示が速い）。
    // 旧登録や生成失敗など永続サムネが無い場合だけ、フォールバックとして小さめに生成し次回のため保存する。
    private const int FallbackThumbWidth = 240;

    private async Task PopulateMetaAsync(IReadOnlyList<ManagedFileViewModel> items)
    {
        foreach (var vm in items)
        {
            try
            {
                var duration = await _cutter.GetDurationAsync(vm.FilePath);
                if (duration > 0)
                {
                    vm.DurationSeconds = duration;
                }

                var thumb = ManagedThumbnailPaths.For(vm.FilePath);
                if (!File.Exists(thumb))
                {
                    var at = duration > 3 ? 3 : duration > 1 ? duration / 2 : 0;
                    await _cutter.ExtractFrameAsync(vm.FilePath, at, thumb, FallbackThumbWidth);
                }

                if (File.Exists(thumb))
                {
                    vm.ThumbnailPath = thumb;
                }
            }
            catch
            {
                // FFmpeg 不可・破損などは動画時間・サムネを省略して継続
            }
        }
    }

    /// <summary>列でソートする。同じ列の再指定で昇順⇄降順をトグルする。</summary>
    public void SortBy(ManagedFileColumn column)
    {
        if (_sortColumn == column)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }

        var sorted = ManagedFileSorter.Sort(Files, _sortColumn, _sortAscending);
        Files.Clear();
        foreach (var vm in sorted)
        {
            Files.Add(vm);
        }
    }

    [RelayCommand]
    private void SetThumbnailSize(string size) =>
        ThumbnailSize = size switch
        {
            "small" => ThumbnailSize.Small,
            "large" => ThumbnailSize.Large,
            _ => ThumbnailSize.Medium,
        };

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private void OpenFile(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(file.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("FileManager.OpenFile", ex);
        }
    }

    [RelayCommand]
    private void OpenShortForm(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        // ショート編集はメイン画面内の遷移（SCR-02）。メインウィンドウを前面にして切り替える
        if (System.Windows.Application.Current.MainWindow is MainWindow main)
        {
            main.NavigateToShortForm(file.FilePath);
        }
    }

    [RelayCommand]
    private void OpenYouTubeUpload(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        new YouTubeUploadWindow(file.FilePath).ShowDialog();
        // アップロード成功でアップロード済みが立つので一覧へ反映
        _ = LoadAsync();
    }

    private bool CanExtractGsp => SelectedCount > 0 && !GspRunning && !WinLoseRunning;

    /// <summary>
    /// 選択中のクリップから世界戦闘力を抽出しファイル名に付与する（FN-21/PRC-13）。
    /// 1 件ずつバックグラウンドで処理し、完了時に結果の要約を表示して一覧を再読込する。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExtractGsp))]
    private async Task ExtractGsp(IList? selectedItems)
    {
        var targets = selectedItems?.OfType<ManagedFileViewModel>()
            .Where(f => File.Exists(f.FilePath)).ToList();
        if (targets is not { Count: > 0 })
        {
            return;
        }

        GspRunning = true;
        _gspCts = new CancellationTokenSource();
        var results = new List<GspExtractionResult>();
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                GspStatus = $"GSP抽出中... {i + 1} / {targets.Count}";
                var path = targets[i].FilePath;
                results.Add(await Task.Run(() => _gsp.ExtractAndRenameAsync(path, _gspCts.Token)));
            }
        }
        catch (OperationCanceledException)
        {
            // 画面クローズ等で中断（ここまでの結果だけ反映する）
        }
        finally
        {
            GspStatus = "";
            GspRunning = false;
            _gspCts.Dispose();
            _gspCts = null;
        }

        await LoadAsync();
        ShowGspSummary(results);
    }

    private bool CanDetectWinLose => SelectedCount > 0 && !GspRunning && !WinLoseRunning;

    /// <summary>
    /// 選択中のクリップの勝敗を判定しファイル名に `_W`/`_L` を付与する（FN-22/PRC-14）。
    /// 1 件ずつバックグラウンドで処理し、完了時に結果の要約を表示して一覧を再読込する。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDetectWinLose))]
    private async Task DetectWinLose(IList? selectedItems)
    {
        var targets = selectedItems?.OfType<ManagedFileViewModel>()
            .Where(f => File.Exists(f.FilePath)).ToList();
        if (targets is not { Count: > 0 })
        {
            return;
        }

        WinLoseRunning = true;
        _winLoseCts = new CancellationTokenSource();
        var results = new List<WinLoseResult>();
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                WinLoseStatus = $"勝敗判定中... {i + 1} / {targets.Count}";
                var path = targets[i].FilePath;
                results.Add(await Task.Run(() => _winLose.DetectAndRenameAsync(path, _winLoseCts.Token)));
            }
        }
        catch (OperationCanceledException)
        {
            // 画面クローズ等で中断（ここまでの結果だけ反映する）
        }
        finally
        {
            WinLoseStatus = "";
            WinLoseRunning = false;
            _winLoseCts.Dispose();
            _winLoseCts = null;
        }

        await LoadAsync();
        ShowWinLoseSummary(results);
    }

    private static void ShowWinLoseSummary(IReadOnlyList<WinLoseResult> results)
    {
        if (results.Count == 0)
        {
            return;
        }

        var ok = results.Count(r => r.Success);
        var lines = results.Select(r => r.Success
            ? $"{Describe(r.Outcome)} {Path.GetFileName(r.NewPath ?? r.InputPath)}"
            : $"✖ {Path.GetFileName(r.InputPath)} — {r.Message}");
        System.Windows.MessageBox.Show(
            $"勝敗判定 完了: {ok} / {results.Count} 件\n\n{string.Join("\n", lines)}",
            "勝敗判定", System.Windows.MessageBoxButton.OK,
            ok == results.Count ? System.Windows.MessageBoxImage.Information : System.Windows.MessageBoxImage.Warning);
    }

    private static string Describe(MatchOutcome outcome) => outcome switch
    {
        MatchOutcome.Win => "〇勝ち",
        MatchOutcome.Lose => "●負け",
        _ => "－判定不可",
    };

    /// <summary>画面クローズ時に実行中の GSP 抽出・勝敗判定を中断する。</summary>
    public void CancelGsp()
    {
        _gspCts?.Cancel();
        _winLoseCts?.Cancel();
    }

    private static void ShowGspSummary(IReadOnlyList<GspExtractionResult> results)
    {
        if (results.Count == 0)
        {
            return;
        }

        var ok = results.Count(r => r.Success);
        var lines = results.Select(r => r.Success
            ? $"✔ {Path.GetFileName(r.NewPath ?? r.InputPath)}"
            : $"✖ {Path.GetFileName(r.InputPath)} — {r.Message}");
        System.Windows.MessageBox.Show(
            $"GSP抽出 完了: 成功 {ok} / {results.Count} 件\n\n{string.Join("\n", lines)}",
            "GSP抽出", System.Windows.MessageBoxButton.OK,
            ok == results.Count ? System.Windows.MessageBoxImage.Information : System.Windows.MessageBoxImage.Warning);
    }

    [RelayCommand]
    private void OpenContainingFolder(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file.FilePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("FileManager.OpenContainingFolder", ex);
        }
    }

    private static void OnUploadedChanged(ManagedFileViewModel file) =>
        AppSettings.Instance.SetUploaded(file.FilePath, file.Uploaded);
}
