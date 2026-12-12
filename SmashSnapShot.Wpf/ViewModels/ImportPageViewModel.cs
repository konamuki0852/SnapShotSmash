using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>同じ録画をもう一度取り込もうとしたときの選択。</summary>
public enum DuplicateChoice
{
    Reanalyze,
    OpenExisting,
    Skip,
}

/// <summary>同じ録画の取り込み直しの確認（SCR-14 表示・活性条件）。</summary>
public sealed record DuplicatePrompt(string FileName, string Message, string OpenLabel);

/// <summary>
/// 取り込む（SCR-14）の ViewModel。録画を確かめて解析ジョブを投入し（PRC-01）、今回の起動中の取り込みと、
/// 試合 DB にある最近保存した録画を「最近の取り込み」に並べる。
/// </summary>
public sealed partial class ImportPageViewModel : ObservableObject
{
    /// <summary>保存済みの録画を出す期間（日）。</summary>
    public const int RecentDays = 30;

    /// <summary>保存済みの録画を出す最大件数。</summary>
    public const int RecentLimit = 20;

    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private readonly List<ImportItemViewModel> _session = [];
    private readonly HashSet<long> _hiddenRecordings = [];
    private List<ImportItemViewModel> _saved = [];
    private TaskCompletionSource<DuplicateChoice>? _duplicateAnswer;

    public ImportPageViewModel(AppHost host, ShellViewModel shell)
    {
        _host = host;
        _shell = shell;
        CreateAnalysis = (path, parameters) => new AnalyzeRecordingJob(path, parameters, _host.Settings.DefaultMyFighter,
            (before, fighter) => _host.Matches?.LatestGsp(before, fighter), before => _host.Matches?.LatestTotalGsp(before)).RunAsync;
        host.Jobs.JobFinished += (_, job) =>
        {
            if (job.Kind is JobKind.Save or JobKind.Import or JobKind.Rejudge)
            {
                RefreshSaved();
            }
        };
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.IsFFmpegAvailable) or nameof(ShellViewModel.NeedsSetup))
            {
                OnPropertyChanged(nameof(ShowFFmpegBanner));
            }
            else if (e.PropertyName == nameof(ShellViewModel.FFmpegNotFoundText))
            {
                OnPropertyChanged(nameof(FFmpegNotFoundText));
            }
        };
        RefreshSaved();
    }

    /// <summary>解析ジョブの本体を作る（録画のパスと検出パラメータから。テストでは偽の本体に差し替える）。</summary>
    internal Func<string, DetectionParameters, Func<JobContext, Task<object?>>> CreateAnalysis { get; set; }

    /// <summary>最近の取り込み（今回の起動中の取り込み→保存済みの録画、それぞれ新しい順）。</summary>
    public ObservableCollection<ImportItemViewModel> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    /// <summary>確認待ちの録画数（左ナビ ① のバッジ・終了確認）。</summary>
    public int PendingReviewCount => _session.Count(i => i.State == ImportState.PendingReview);

    /// <summary>今回の起動中に取り込んだ行。</summary>
    public IReadOnlyList<ImportItemViewModel> SessionItems => _session;

    public string DetectionText => $"検出: {DetectionProfiles.Label(_host.Settings.Profile)}";

    public string SaveRootText => string.IsNullOrWhiteSpace(_host.Settings.SaveRoot) ? "保存先: 未設定" : $"保存先: {_host.Settings.SaveRoot}";

    /// <summary>録画の自動分割の状態（SCR-14-I03。FN-31）。</summary>
    public string ScheduleText => _host.Settings.Schedule is { Enabled: true } schedule
        ? $"自動分割: 毎日 {schedule.TimeOfDay.ToString("H:mm", System.Globalization.CultureInfo.InvariantCulture)}"
        : "自動分割: オフ";

    public bool ShowFFmpegBanner => _shell.IsFFmpegAvailable == false;

    public bool ShowSaveRootBanner => _host.NeedsSaveRoot;

    /// <summary>取り込み直しの確認（表示中のみ）。</summary>
    [ObservableProperty]
    private DuplicatePrompt? duplicatePrompt;

    /// <summary>このページが表示されたとき（設定で変えた検出方法・保存先を映す）。</summary>
    public void OnShown()
    {
        OnPropertyChanged(nameof(DetectionText));
        OnPropertyChanged(nameof(SaveRootText));
        OnPropertyChanged(nameof(ScheduleText));
        OnPropertyChanged(nameof(ShowSaveRootBanner));
        OnPropertyChanged(nameof(ShowFFmpegBanner));
    }

    /// <summary>
    /// 録画を取り込む（PRC-01）。準備が済んでいなければ準備を促し、対応していない形式は除き、同じ録画の取り込み直しは確かめてから、
    /// 録画ごとに解析ジョブを投入する。
    /// </summary>
    public async Task AddFilesAsync(IEnumerable<string> paths)
    {
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            return;
        }

        if (_shell.IsFFmpegAvailable is null)
        {
            await _shell.RefreshSetupStateAsync();
        }

        if (_shell.NeedsSetup)
        {
            OnShown();
            _shell.RequestSetup(files); // 準備ができたら、このまま取り込む
            return;
        }

        var rejected = files.Where(f => !VideoFileTypes.IsAllowed(f) || !File.Exists(f)).ToList();
        if (rejected.Count > 0)
        {
            var names = string.Join("、", rejected.Take(3).Select(f => Path.GetFileName(f)));
            _shell.ShowToast(new ShellToast(
                $"録画として取り込めないファイルを {rejected.Count} 件除きました（{names}{(rejected.Count > 3 ? " ほか" : "")}）。対応形式は mp4 / mov / mkv / ts / m2ts / avi / webm です。",
                null, null, IsError: true));
        }

        foreach (var path in files.Except(rejected))
        {
            await AddOneAsync(path);
        }
    }

    [RelayCommand]
    private async Task ChooseFilesAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "録画ファイルを選ぶ",
            Filter = "録画ファイル|" + string.Join(";", VideoFileTypes.Extensions.Select(e => "*" + e)),
            Multiselect = true,
        };
        if (Directory.Exists(_host.Settings.LastOpenFolder))
        {
            dialog.InitialDirectory = _host.Settings.LastOpenFolder;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _host.Settings.LastOpenFolder = Path.GetDirectoryName(dialog.FileNames[0]);
        _host.SaveSettings();
        await AddFilesAsync(dialog.FileNames);
    }

    // ---- 行の操作 ----

    [RelayCommand]
    private void Cancel(ImportItemViewModel item)
    {
        if (item.Job is { IsFinished: false } job)
        {
            _host.Jobs.Cancel(job);
        }
    }

    [RelayCommand]
    private void Review(ImportItemViewModel item) => _shell.OpenReview(item);

    [RelayCommand]
    private void Retry(ImportItemViewModel item) => StartAnalysis(item);

    [RelayCommand]
    private void OpenLibrary(ImportItemViewModel item) => _shell.OpenLibrary(item.RecordingId);

    [RelayCommand]
    private void Remove(ImportItemViewModel item)
    {
        if (!item.CanRemove)
        {
            return;
        }

        if (item.IsSession)
        {
            item.DiscardAnalysis();
            _session.Remove(item);
        }

        if (item.RecordingId is long id)
        {
            _hiddenRecordings.Add(id);
        }

        RebuildItems();
    }

    // ---- 準備の案内帯（SCR-14-I07） ----

    [RelayCommand]
    private void ChooseSaveRoot()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "試合の保存先（保存ルート）を選ぶ" };
        if (_host.SuggestSaveRoot() is { } suggestion && Directory.Exists(suggestion))
        {
            dialog.InitialDirectory = suggestion;
        }

        if (dialog.ShowDialog() == true)
        {
            SetSaveRoot(dialog.FolderName);
        }
    }

    /// <summary>保存ルートを決める。書き込めなければ理由を通知する（ERR-13）。</summary>
    public void SetSaveRoot(string folder)
    {
        try
        {
            _host.SetSaveRoot(folder);
        }
        catch (SaveRootUnavailableException ex)
        {
            var (summary, hint, _) = FriendlyError.Describe(ex);
            _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
        }

        OnShown();
        _shell.NotifySetupChanged();
    }

    /// <summary>FFmpeg の入れ方（案内帯）。</summary>
    public string FFmpegInstallHint => "録画の解析と保存に、無料のソフト FFmpeg を使います。" + SetupTexts.FFmpegInstallHint;

    /// <summary>確かめても見つからなかったときの一文（時刻つき）。</summary>
    public string? FFmpegNotFoundText => _shell.FFmpegNotFoundText;

    [RelayCommand]
    private Task RecheckFFmpegAsync() => _shell.RefreshSetupStateAsync();

    [RelayCommand]
    private void OpenFFmpegDownload() => OpenWithShell(SetupTexts.FFmpegDownloadUrl);

    /// <summary>ffmpeg.exe を置くフォルダ（アプリのフォルダ）を開く。</summary>
    [RelayCommand]
    private void OpenAppFolder() => OpenWithShell(SetupTexts.AppFolder);

    private static void OpenWithShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Warn("Import.Open", ex.Message);
        }
    }

    [RelayCommand]
    private void OpenSettings() => _shell.NavigateCommand.Execute(ShellPage.Settings);

    // ---- 取り込み直しの確認 ----

    [RelayCommand]
    private void ResolveDuplicate(DuplicateChoice choice)
    {
        DuplicatePrompt = null;
        _duplicateAnswer?.TrySetResult(choice);
    }

    private async Task<DuplicateChoice> AskDuplicateAsync(DuplicatePrompt prompt)
    {
        _duplicateAnswer = new TaskCompletionSource<DuplicateChoice>();
        DuplicatePrompt = prompt;
        return await _duplicateAnswer.Task;
    }

    private async Task AddOneAsync(string path)
    {
        var existing = _session.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is { IsBusy: true })
        {
            _shell.ShowToast(new ShellToast($"{existing.FileName} はすでに取り込み中です。", null, null, IsError: false));
            return;
        }

        if (existing is { State: ImportState.PendingReview })
        {
            var choice = await AskDuplicateAsync(new DuplicatePrompt(existing.FileName,
                "この録画は解析が終わり、確認待ちです。解析し直すと、確認中の内容は消えます。", "解析済みの結果を開く"));
            if (choice == DuplicateChoice.OpenExisting)
            {
                _shell.OpenReview(existing);
            }
            else if (choice == DuplicateChoice.Reanalyze)
            {
                StartAnalysis(existing);
            }

            return;
        }

        if (FindStoredRecording(path) is { } stored)
        {
            var choice = await AskDuplicateAsync(new DuplicatePrompt(Path.GetFileName(path),
                "この録画の試合はすでに保存しています。解析し直して保存すると、同じ番号の試合は新しい内容で置き換わります。", "保存済みの試合を見る"));
            if (choice == DuplicateChoice.OpenExisting)
            {
                _shell.OpenLibrary(stored.Id);
                return;
            }

            if (choice == DuplicateChoice.Skip)
            {
                return;
            }
        }

        var item = existing ?? new ImportItemViewModel(path, ImportItemViewModel.TryGetSize(path));
        _session.Remove(item);
        _session.Insert(0, item);
        StartAnalysis(item);
    }

    // 同じパスで、更新日時も同じ（秒単位）録画が試合 DB にあれば返す。
    private StoredRecording? FindStoredRecording(string path)
    {
        try
        {
            var stored = _host.Matches?.FindRecording(path);
            var modified = File.GetLastWriteTime(path);
            return stored?.FileModifiedAt is DateTime known && Math.Abs((known - modified).TotalSeconds) < 1 ? stored : null;
        }
        catch (DbException ex)
        {
            AppLog.Error("Import.FindRecording", ex);
            return null;
        }
    }

    /// <summary>確認画面の「検出の調整」: 選んだ検出パラメータで、この録画だけ解析し直す。</summary>
    public void Reanalyze(ImportItemViewModel item, DetectionParameters parameters) => StartAnalysis(item, parameters);

    /// <summary>ジョブの対象の取り込み行（通知の「確認する」で確認画面を開く）。</summary>
    public ImportItemViewModel? FindByJob(Job job) => _session.FirstOrDefault(i => i.Job == job);

    private void StartAnalysis(ImportItemViewModel item, DetectionParameters? parameters = null)
    {
        try
        {
            var job = _host.Jobs.Enqueue(JobKind.Analyze, "解析", item.FileName, [item.Path],
                CreateAnalysis(item.Path, parameters ?? _host.Settings.EffectiveDetection));
            item.PropertyChanged -= OnItemChanged;
            item.PropertyChanged += OnItemChanged;
            item.AttachAnalysis(job);
        }
        catch (JobConflictException)
        {
            _shell.ShowToast(new ShellToast($"{item.FileName} は別の処理が進んでいます。終わってからやり直してください。", null, null, IsError: true));
        }

        RebuildItems();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImportItemViewModel.State))
        {
            OnPropertyChanged(nameof(PendingReviewCount));
        }
    }

    /// <summary>アプリの終了時: 確認待ちの解析結果の作業ファイル（サムネ）を消す。</summary>
    public void DiscardPendingAnalyses()
    {
        foreach (var item in _session)
        {
            item.DiscardAnalysis();
        }
    }

    /// <summary>試合 DB から最近保存した録画を読み直す。</summary>
    public void RefreshSaved()
    {
        if (_host.Matches is null)
        {
            return;
        }

        try
        {
            _saved = [.. _host.Matches.RecentRecordings(DateTime.Now.AddDays(-RecentDays), RecentLimit).Select(ImportItemViewModel.FromSaved)];
        }
        catch (DbException ex)
        {
            AppLog.Error("Import.RefreshSaved", ex);
        }

        RebuildItems();
    }

    private void RebuildItems()
    {
        var sessionIds = _session.Select(i => i.RecordingId).OfType<long>().ToHashSet();
        var sessionPaths = _session.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = _session
            .Concat(_saved.Where(s => s.RecordingId is long id && !_hiddenRecordings.Contains(id)
                && !sessionIds.Contains(id) && !sessionPaths.Contains(s.Path)))
            .ToList();

        Items.Clear();
        foreach (var row in rows)
        {
            Items.Add(row);
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(PendingReviewCount));
    }
}
