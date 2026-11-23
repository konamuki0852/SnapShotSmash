using System.Collections.Specialized;
using System.ComponentModel;
using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>シェルの左ナビで切り替えるページ（並びは作業の順番）。</summary>
public enum ShellPage
{
    Import,
    Library,
    Shorts,
    Settings,
}

/// <summary>右下の通知 1 件（要約と、関連ページへのリンク）。</summary>
public sealed record ShellToast(string Message, string? ActionLabel, Action? Action, bool IsError);

/// <summary>
/// シェル（SCR-13）とジョブパネル（SCR-20）の ViewModel。ページの切替・バッジ・準備状況・ジョブの表示と操作・通知・終了確認を受け持つ。
/// </summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Func<Task<bool>> _checkFFmpeg;
    private readonly Dictionary<ShellPage, object> _pages;

    /// <param name="host">アプリ全体で共有するもの。</param>
    /// <param name="checkFFmpeg">FFmpeg が使えるかを調べる処理（既定は実際に起動して確かめる）。</param>
    public ShellViewModel(AppHost host, Func<Task<bool>>? checkFFmpeg = null)
    {
        _host = host;
        _checkFFmpeg = checkFFmpeg ?? FFmpegLocator.IsAvailableAsync;
        ImportPage = new ImportPageViewModel(host, this);
        ImportPage.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportPageViewModel.PendingReviewCount))
            {
                PendingReviewCount = ImportPage.PendingReviewCount;
            }
        };
        _pages = new()
        {
            [ShellPage.Import] = ImportPage,
            [ShellPage.Library] = LibraryPage = new LibraryPageViewModel(host, this),
            [ShellPage.Shorts] = ShortsPage = new ShortsPageViewModel(host, this),
            [ShellPage.Settings] = SettingsPage = new SettingsPageViewModel(host, this),
        };
        notifyOnJobComplete = host.Settings.NotifyOnJobComplete;
        if (host.DbError is { } dbError)
        {
            var (summary, hint, _) = FriendlyError.Describe(dbError);
            DbErrorSummary = summary;
            DbErrorHint = hint;
        }

        Jobs = host.Jobs;
        Jobs.Active.CollectionChanged += OnActiveChanged;
        Jobs.History.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HistoryText));
        Jobs.JobFinished += OnJobFinished;
        foreach (var job in Jobs.Active)
        {
            job.PropertyChanged += OnJobPropertyChanged;
        }

        RefreshCounts();
        RebuildActiveJobs();
    }

    /// <summary>ウィンドウを閉じてよくなった（終了確認で選ばれた）。</summary>
    public event EventHandler? CloseRequested;

    /// <summary>表示バージョン（Major.Minor.Fix）。</summary>
    public string VersionText => $"v{string.Join('.', AppInfo.Version.Split('.').Take(3))}";

    public string VersionToolTip => $"バージョン {AppInfo.Version}（主.副.修正.ビルド）";

    // ---- ページ ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageViewModel))]
    private ShellPage currentPage = ShellPage.Import;

    /// <summary>ページの中から開いた下の階層（取り込み結果の確認・ショートスタジオ）。左ナビで移ると閉じる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPageViewModel))]
    private object? detailPage;

    /// <summary>表示中のページ。ページは切り替えても作り直さない（入力中の内容を保つ）。</summary>
    public object CurrentPageViewModel => DetailPage ?? _pages[CurrentPage];

    // ---- ページの画面（PRC-22 (1)・NFR-13） ----
    // シェルは一度開いたページの画面を持ち続け、表示・非表示だけを切り替える（切り替えのたびに画面を作り直さない）。
    // まだ開いていないページは null（起動時に 4 ページ分の画面を作らない）。

    private readonly HashSet<ShellPage> _opened = [ShellPage.Import];

    public object? ImportPageHost => PageHost(ShellPage.Import);

    public object? LibraryPageHost => PageHost(ShellPage.Library);

    public object? ShortsPageHost => PageHost(ShellPage.Shorts);

    public object? SettingsPageHost => PageHost(ShellPage.Settings);

    public bool IsImportPageShown => IsPageShown(ShellPage.Import);

    public bool IsLibraryPageShown => IsPageShown(ShellPage.Library);

    public bool IsShortsPageShown => IsPageShown(ShellPage.Shorts);

    public bool IsSettingsPageShown => IsPageShown(ShellPage.Settings);

    private object? PageHost(ShellPage page) => _opened.Contains(page) ? _pages[page] : null;

    private bool IsPageShown(ShellPage page) => DetailPage is null && CurrentPage == page;

    partial void OnDetailPageChanged(object? value) => NotifyPageHosts();

    private void NotifyPageHosts()
    {
        foreach (var name in new[]
        {
            nameof(ImportPageHost), nameof(LibraryPageHost), nameof(ShortsPageHost), nameof(SettingsPageHost),
            nameof(IsImportPageShown), nameof(IsLibraryPageShown), nameof(IsShortsPageShown), nameof(IsSettingsPageShown),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>① 取り込む。</summary>
    public ImportPageViewModel ImportPage { get; }

    /// <summary>② 試合。</summary>
    public LibraryPageViewModel LibraryPage { get; }

    /// <summary>③ ショート。</summary>
    public ShortsPageViewModel ShortsPage { get; }

    /// <summary>設定。</summary>
    public SettingsPageViewModel SettingsPage { get; }

    /// <summary>ページへ移る。いま表示中のページなら、開いている下の階層（確認画面など）を閉じて戻る。</summary>
    [RelayCommand]
    private void Navigate(ShellPage page)
    {
        if (CurrentPage != page)
        {
            CurrentPage = page; // 下の階層を閉じて表示し直すのは OnCurrentPageChanged
        }
        else if (DetailPage is not null)
        {
            DetailPage = null;
            ShowPage(page);
        }
    }

    // 左ナビ（クリック・キーボード・支援技術での選択のどれでも）でページが変わった
    partial void OnCurrentPageChanged(ShellPage value)
    {
        _opened.Add(value);
        DetailPage = null;
        ShowPage(value);
        NotifyPageHosts();
    }

    private void ShowPage(ShellPage page)
    {
        if (page == ShellPage.Import)
        {
            ImportPage.OnShown();
        }
        else if (page == ShellPage.Library)
        {
            LibraryPage.OnShown();
        }
        else if (page == ShellPage.Shorts)
        {
            ShortsPage.OnShown();
        }
        else if (page == ShellPage.Settings)
        {
            SettingsPage.OnShown();
        }
    }

    /// <summary>録画の取り込み結果の確認（SCR-15）を開く。確認中の内容は取り込み行が持ち続ける。</summary>
    public void OpenReview(ImportItemViewModel item)
    {
        if (item.Analysis is null)
        {
            return;
        }

        item.Review ??= new ReviewPageViewModel(_host, this, item);
        item.Review.OnShown();
        CurrentPage = ShellPage.Import;
        DetailPage = item.Review;
    }

    /// <summary>試合ライブラリ（SCR-16）を開く。録画を指定するとその録画の試合に絞る。</summary>
    public void OpenLibrary(long? recordingId)
    {
        Navigate(ShellPage.Library);
        if (recordingId is not null)
        {
            LibraryPage.ShowRecording(recordingId);
        }
    }

    /// <summary>試合ライブラリでその試合を選んだ状態にする（ショート一覧の「元の試合を開く」）。</summary>
    public void OpenLibraryMatch(long matchId)
    {
        Navigate(ShellPage.Library);
        LibraryPage.ShowMatch(matchId);
    }

    /// <summary>
    /// 試合でショートスタジオ（SCR-17）を開く。試合ファイルが無いと分かっていれば開かず理由を出す
    /// （UI スレッドではディスクを読まない。分からないときは開き、スタジオが動画を読むときに扱う。PRC-22 (2)）。
    /// </summary>
    public void OpenStudio(MatchRecord match)
    {
        if (!_host.Files.ExistsOrAssume(match.ClipPath))
        {
            ShowToast(new ShellToast("試合ファイルが見つからないため、ショートを作れません（移動・削除された可能性があります）。", null, null, IsError: true));
            return;
        }

        ShowStudio(new StudioPageViewModel(_host, this, match, match.ClipPath));
    }

    /// <summary>ライブラリ外の動画でショートスタジオを開く（試合情報の差し込みは空欄）。</summary>
    public void OpenStudioForFile(string path) => ShowStudio(new StudioPageViewModel(_host, this, null, path));

    /// <summary>この起動中にショートの書き出しを始めた試合（「続けて次の勝ち試合」の候補から外す）。</summary>
    public HashSet<long> StudioStarted { get; } = [];

    private void ShowStudio(StudioPageViewModel studio)
    {
        CurrentPage = ShellPage.Shorts;
        DetailPage = studio;
    }

    // 下の階層を離れたら後片付け（スタジオは設定を次へ引き継ぐよう保存し、一時画像を消す）
    partial void OnDetailPageChanged(object? oldValue, object? newValue)
    {
        if (oldValue is StudioPageViewModel studio && !ReferenceEquals(oldValue, newValue))
        {
            studio.Close();
        }
    }

    /// <summary>
    /// 準備（FFmpeg・保存ルート）が要る操作をしようとした。初回ガイド（SCR-21）を開く。
    /// 準備は済んでいて試合データを開けていないだけなら、その理由（ERR-12）を出す。
    /// </summary>
    /// <param name="pendingFiles">準備ができたら取り込む録画（取り込もうとしてドロップされたもの）。</param>
    public void RequestSetup(IReadOnlyList<string>? pendingFiles = null)
    {
        if (!NeedsSetup && HasDbError)
        {
            ShowToast(new ShellToast($"{DbErrorSummary} {DbErrorHint}".Trim(), "設定へ", () => Navigate(ShellPage.Settings), IsError: true));
            return;
        }

        OpenFirstRunGuide(pendingFiles ?? []);
    }

    /// <summary>初回ガイド（SCR-21）。開いていなければ null。</summary>
    [ObservableProperty]
    private FirstRunGuideViewModel? firstRunGuide;

    /// <summary>初回ガイドを開く（開いていれば開き直す）。</summary>
    public void OpenFirstRunGuide(IReadOnlyList<string> pendingFiles)
    {
        IsJobPanelOpen = false;
        FirstRunGuide?.Detach();
        FirstRunGuide = new FirstRunGuideViewModel(_host, this, pendingFiles);
    }

    /// <summary>初回ガイドを閉じる（「あとで設定する」・最後の手順の後）。</summary>
    public void CloseFirstRunGuide()
    {
        FirstRunGuide?.Detach();
        FirstRunGuide = null;
        ImportPage.OnShown(); // 準備の案内帯を映し直す
    }

    /// <summary>保存ルートなど準備の状況が変わった。</summary>
    public void NotifySetupChanged() => OnPropertyChanged(nameof(NeedsSetup));

    /// <summary>ドラッグ中のファイルがウィンドウの上にある（取り込み画面のドロップ域を強調する）。</summary>
    [ObservableProperty]
    private bool isDraggingFiles;

    /// <summary>どのページへのドロップでも録画を取り込む（SCR-13 操作 5）。</summary>
    public async Task AcceptDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        IsDraggingFiles = false;
        Navigate(ShellPage.Import);
        await ImportPage.AddFilesAsync(paths);
    }

    // ---- バッジ・準備状況 ----

    /// <summary>確認待ちの録画数（① のバッジ）。取り込みページが更新する。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExitBlockers))]
    private int pendingReviewCount;

    /// <summary>試合の総数（② のバッジ）。</summary>
    [ObservableProperty]
    private int matchCount;

    /// <summary>未投稿のショート数（③ のバッジ）。</summary>
    [ObservableProperty]
    private int unuploadedShortCount;

    /// <summary>FFmpeg を使えるか（null は確認中）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsSetup), nameof(FFmpegNotFoundText))]
    private bool? isFFmpegAvailable;

    /// <summary>最後に FFmpeg を確かめた時刻。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FFmpegNotFoundText))]
    private DateTime? lastFFmpegCheck;

    /// <summary>確かめても見つからなかったときの一文（時刻つき）。見つかった・まだ確かめていないときは null。</summary>
    public string? FFmpegNotFoundText => IsFFmpegAvailable == false ? SetupTexts.FFmpegNotFound(LastFFmpegCheck) : null;

    /// <summary>準備が済んでいない（FFmpeg が無い・保存ルートが無い）。設定に注意マークを出す。</summary>
    public bool NeedsSetup => IsFFmpegAvailable == false || _host.NeedsSaveRoot;

    /// <summary>試合データを開けなかったときの要約（ERR-12）。開けていれば null。</summary>
    public string? DbErrorSummary { get; }

    public string? DbErrorHint { get; }

    public bool HasDbError => DbErrorSummary is not null;

    /// <summary>起動直後に FFmpeg を確かめ、準備が済んでいなければ初回ガイドを開く。</summary>
    public async Task InitializeAsync()
    {
        await RefreshSetupStateAsync();
        if (NeedsSetup && FirstRunGuide is null)
        {
            OpenFirstRunGuide([]);
        }
    }

    /// <summary>準備状況を確かめ直す（初回ガイド・設定の「もう一度確認」の後）。</summary>
    public async Task RefreshSetupStateAsync()
    {
        IsFFmpegAvailable = await _checkFFmpeg();
        LastFFmpegCheck = DateTime.Now;
        OnPropertyChanged(nameof(NeedsSetup));
    }

    /// <summary>バッジの件数を DB から読み直す。</summary>
    public void RefreshCounts()
    {
        if (_host.Matches is null || _host.Shorts is null)
        {
            return;
        }

        try
        {
            MatchCount = _host.Matches.Count();
            UnuploadedShortCount = _host.Shorts.Count().NotUploaded;
        }
        catch (DbException ex)
        {
            AppLog.Error("Shell.RefreshCounts", ex);
        }
    }

    // ---- ジョブ ----

    public JobQueue Jobs { get; }

    /// <summary>待機中・実行中のジョブ（実行中→待機中、それぞれ投入順）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TopJobs), nameof(ActiveJobCount), nameof(HasActiveJobs), nameof(JobSummaryText),
        nameof(HiddenJobsText), nameof(HasExitBlockers), nameof(ExitNowLabel))]
    private IReadOnlyList<Job> activeJobs = [];

    /// <summary>左ナビに出す上位 2 件。</summary>
    public IReadOnlyList<Job> TopJobs => [.. ActiveJobs.Take(2)];

    public int ActiveJobCount => ActiveJobs.Count;

    public bool HasActiveJobs => ActiveJobs.Count > 0;

    public string JobSummaryText => HasActiveJobs ? $"処理中のジョブ {ActiveJobCount} 件" : "処理中のジョブはありません";

    /// <summary>左ナビに出しきれない件数（「ほか n 件」）。</summary>
    public string? HiddenJobsText => ActiveJobCount > 2 ? $"ほか {ActiveJobCount - 2} 件" : null;

    /// <summary>「すべて完了まで 約 n 分」。見積もれなければ null。</summary>
    [ObservableProperty]
    private string? totalRemainingText;

    public string HistoryText => $"完了したジョブ {Jobs.History.Count} 件";

    /// <summary>まだ見ていない失敗の件数（パネルを開くと 0 に戻る）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UnseenFailureText))]
    private int unseenFailureCount;

    public string? UnseenFailureText => UnseenFailureCount > 0 ? $"失敗したジョブ {UnseenFailureCount} 件" : null;

    [ObservableProperty]
    private bool isJobPanelOpen;

    [ObservableProperty]
    private bool isHistoryExpanded;

    /// <summary>ジョブが終わったら通知する（オフでも失敗は通知する）。</summary>
    [ObservableProperty]
    private bool notifyOnJobComplete;

    [RelayCommand]
    private void ToggleJobPanel() => IsJobPanelOpen = !IsJobPanelOpen;

    [RelayCommand]
    private void ToggleHistory() => IsHistoryExpanded = !IsHistoryExpanded;

    [RelayCommand]
    private void CancelJob(Job job) => Jobs.Cancel(job);

    [RelayCommand]
    private void RetryJob(Job job)
    {
        try
        {
            Jobs.Retry(job);
        }
        catch (JobConflictException)
        {
            ShowToast(new ShellToast("同じ対象の処理がまだ進んでいます。終わってからやり直してください。", null, null, IsError: true));
        }
    }

    /// <summary>完了したジョブの結果のページへ移る（SCR-20 の「確認する／開く」・通知のリンク）。</summary>
    [RelayCommand]
    private void OpenJobResult(Job job)
    {
        IsJobPanelOpen = false;
        if (job.Kind == JobKind.Analyze && ImportPage.FindByJob(job) is { CanReview: true } item)
        {
            OpenReview(item);
            return;
        }

        Navigate(job.Kind switch
        {
            JobKind.Analyze => ShellPage.Import,
            JobKind.Render or JobKind.Upload => ShellPage.Shorts,
            _ => ShellPage.Library,
        });
    }

    partial void OnIsJobPanelOpenChanged(bool value)
    {
        if (value)
        {
            UnseenFailureCount = 0;
        }
    }

    partial void OnNotifyOnJobCompleteChanged(bool value)
    {
        _host.Settings.NotifyOnJobComplete = value;
        _host.SaveSettings();
    }

    private void OnActiveChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (Job job in e.OldItems ?? Array.Empty<Job>())
        {
            job.PropertyChanged -= OnJobPropertyChanged;
        }

        foreach (Job job in e.NewItems ?? Array.Empty<Job>())
        {
            job.PropertyChanged += OnJobPropertyChanged;
        }

        RebuildActiveJobs();
        if (IsWaitingToExit && !HasActiveJobs)
        {
            IsWaitingToExit = false;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Job.State))
        {
            RebuildActiveJobs();
        }
        else if (e.PropertyName == nameof(Job.Progress))
        {
            UpdateTotalRemaining();
        }
    }

    private void RebuildActiveJobs()
    {
        ActiveJobs = [.. Jobs.Active.OrderBy(j => j.State == JobState.Running ? 0 : 1).ThenBy(j => j.Id)];
        UpdateTotalRemaining();
    }

    private void UpdateTotalRemaining() =>
        TotalRemainingText = JobDisplay.TotalRemainingText(ActiveJobs.Select(j => (j.State, j.Progress)));

    private void OnJobFinished(object? sender, Job job)
    {
        RefreshCounts();
        if (job.State == JobState.Failed)
        {
            if (!IsJobPanelOpen)
            {
                UnseenFailureCount++;
            }

            var summary = job.Error is null ? "原因が分かりません。" : FriendlyError.Describe(job.Error).Summary;
            ShowToast(new ShellToast($"{job.Title}に失敗しました（{job.Target}）。{summary}", "詳細", () => IsJobPanelOpen = true, IsError: true));
        }
        else if (job.State == JobState.Completed && NotifyOnJobComplete)
        {
            ShowToast(new ShellToast($"{job.Title}が終わりました（{job.Target}）", JobDisplay.ResultActionLabel(job.Kind),
                () => OpenJobResult(job), IsError: false));
        }
    }

    // ---- 通知 ----

    /// <summary>表示中の通知（1 件。新しい通知で置き換わる）。</summary>
    [ObservableProperty]
    private ShellToast? toast;

    public void ShowToast(ShellToast value) => Toast = value;

    [RelayCommand]
    private void DismissToast() => Toast = null;

    [RelayCommand]
    private void RunToastAction()
    {
        var action = Toast?.Action;
        Toast = null;
        action?.Invoke();
    }

    // ---- 終了 ----

    /// <summary>終了の前に確認が要る（進行中のジョブ・確認待ちの録画がある）。</summary>
    public bool HasExitBlockers => HasActiveJobs || PendingReviewCount > 0;

    [ObservableProperty]
    private bool isExitConfirmOpen;

    /// <summary>ジョブが終わるのを待ってから終了する。</summary>
    [ObservableProperty]
    private bool isWaitingToExit;

    /// <summary>中止して後片付けを待っている。</summary>
    [ObservableProperty]
    private bool isShuttingDown;

    /// <summary>すぐ終了するボタンの文言（ジョブがあれば中止してから終了する）。</summary>
    public string ExitNowLabel => HasActiveJobs ? "中止して終了" : "終了する";

    /// <summary>終了確認の本文。</summary>
    public string ExitMessage
    {
        get
        {
            var lines = new List<string>();
            if (HasActiveJobs)
            {
                lines.Add($"処理中のジョブが {ActiveJobCount} 件あります。中止すると、終わっていない分は残りません（保存済みの試合は残ります）。");
            }

            if (PendingReviewCount > 0)
            {
                lines.Add($"確認待ちの録画が {PendingReviewCount} 件あります。終了すると解析結果は消えます（もう一度取り込めば解析し直せます）。");
            }

            return string.Join("\n", lines);
        }
    }

    /// <summary>
    /// ウィンドウを閉じようとした。すぐ閉じてよければ true。確認が要れば確認を開いて false
    /// （選ばれたら <see cref="CloseRequested"/> で知らせる）。
    /// </summary>
    public bool TryExit()
    {
        if (IsShuttingDown)
        {
            return false;
        }

        if (!HasExitBlockers)
        {
            return true;
        }

        OnPropertyChanged(nameof(ExitMessage));
        IsExitConfirmOpen = true;
        return false;
    }

    /// <summary>ウィンドウを閉じた: 確認待ちの解析結果など、メモリ上だけの作業ファイルを片付ける。</summary>
    public void OnClosed()
    {
        ImportPage.DiscardPendingAnalyses();
        (DetailPage as StudioPageViewModel)?.Close();
    }

    /// <summary>「中止して終了」: すべてのジョブを中止し、後片付けを待ってから閉じる。</summary>
    [RelayCommand]
    private async Task ExitCancelingJobsAsync()
    {
        IsExitConfirmOpen = false;
        IsWaitingToExit = false;
        IsShuttingDown = true;
        await Jobs.ShutdownAsync(TimeSpan.FromSeconds(10));
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>「待ってから終了」: ジョブがすべて終わったら閉じる（ジョブが無ければすぐ閉じる）。</summary>
    [RelayCommand]
    private void ExitAfterJobs()
    {
        IsExitConfirmOpen = false;
        if (!HasActiveJobs)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        IsWaitingToExit = true;
    }

    [RelayCommand]
    private void CancelExit()
    {
        IsExitConfirmOpen = false;
        IsWaitingToExit = false;
    }

    /// <summary>Esc: 開いている重ね表示を閉じる。</summary>
    [RelayCommand]
    private void CloseOverlays()
    {
        if (IsExitConfirmOpen)
        {
            IsExitConfirmOpen = false;
        }
        else if (FirstRunGuide is not null)
        {
            CloseFirstRunGuide();
        }
        else
        {
            IsJobPanelOpen = false;
        }
    }
}
