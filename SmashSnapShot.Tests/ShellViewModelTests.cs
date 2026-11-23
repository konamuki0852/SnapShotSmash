using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>シェル（SCR-13）とジョブパネル（SCR-20）の振る舞いの検証（TC-19e）。</summary>
public sealed class ShellViewModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private int _saves;

    public ShellViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = AppHost.Start(_settings, () => _saves++, Path.Combine(_dir, "library.db"), uiContext: null);
    }

    public void Dispose()
    {
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    private ShellViewModel CreateShell(bool ffmpeg = true) => new(_host, () => Task.FromResult(ffmpeg));

    // ---- ページ ----

    [Fact]
    public void Navigate_switches_page_and_keeps_page_instances()
    {
        var shell = CreateShell();
        var import = shell.CurrentPageViewModel;

        shell.NavigateCommand.Execute(ShellPage.Library);
        Assert.Equal(ShellPage.Library, shell.CurrentPage);
        Assert.NotSame(import, shell.CurrentPageViewModel);

        shell.NavigateCommand.Execute(ShellPage.Import);
        Assert.Same(import, shell.CurrentPageViewModel);
    }

    [Fact]
    public void Navigating_closes_the_detail_page_even_to_the_same_page()
    {
        var shell = CreateShell();
        shell.NavigateCommand.Execute(ShellPage.Shorts);
        shell.DetailPage = new object(); // 中身は問わない（下の階層があること）

        shell.NavigateCommand.Execute(ShellPage.Shorts);

        Assert.Null(shell.DetailPage);
    }

    [Fact]
    public void Page_hosts_are_created_on_first_visit_and_kept_while_only_one_page_is_shown()
    {
        // TC-25c（PRC-22 (1)）: 画面は初めて開いたときに作り、以後は表示・非表示だけを切り替える
        var shell = CreateShell();
        Assert.Same(shell.ImportPage, shell.ImportPageHost);
        Assert.Null(shell.LibraryPageHost);
        Assert.Null(shell.SettingsPageHost);

        foreach (var page in new[] { ShellPage.Library, ShellPage.Shorts, ShellPage.Settings, ShellPage.Import, ShellPage.Library })
        {
            shell.NavigateCommand.Execute(page);
            Assert.Equal(1, ShownPages(shell));
        }

        Assert.True(shell.IsLibraryPageShown);
        Assert.Same(shell.LibraryPage, shell.LibraryPageHost);
        Assert.Same(shell.ShortsPage, shell.ShortsPageHost);
        Assert.Same(shell.SettingsPage, shell.SettingsPageHost);
    }

    [Fact]
    public void No_page_is_shown_while_a_detail_page_is_open()
    {
        var shell = CreateShell();
        shell.NavigateCommand.Execute(ShellPage.Library);
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        shell.DetailPage = new object();
        Assert.Equal(0, ShownPages(shell));
        Assert.Contains(nameof(ShellViewModel.IsLibraryPageShown), changed);

        shell.NavigateCommand.Execute(ShellPage.Library);
        Assert.True(shell.IsLibraryPageShown);
    }

    private static int ShownPages(ShellViewModel shell) =>
        new[] { shell.IsImportPageShown, shell.IsLibraryPageShown, shell.IsShortsPageShown, shell.IsSettingsPageShown }.Count(s => s);

    [Fact]
    public void Studio_is_not_opened_when_the_match_file_is_missing()
    {
        var shell = CreateShell();
        var match = new MatchRecord(1, 1, "rec", null, DateTime.Today, 1, 0, 60, 60, DateTime.Today,
            Path.Combine(_dir, "無い.mp4"), null, MatchInfo.Empty, false, DateTime.Today);

        shell.OpenStudio(match);

        Assert.Null(shell.DetailPage);
        Assert.True(shell.Toast?.IsError);
    }

    // ---- バッジ・準備状況 ----

    [Fact]
    public void RefreshCounts_reads_match_and_unuploaded_short_counts()
    {
        var matchId = _host.Matches!.SaveMatch(
            new RecordingEntry(@"C:\rec.mp4", "rec", new DateTime(2026, 10, 1, 20, 0, 0), RecordingDateSource.CreationTime),
            new MatchEntry(1, 0, 60, 60, new DateTime(2026, 10, 1, 20, 0, 0), @"C:\rec_001.mp4", null, MatchInfo.Empty));
        _host.Shorts!.Add(matchId, @"C:\s1.mp4", null, DateTime.Now);
        _host.Shorts.Add(matchId, @"C:\s2.mp4", null, DateTime.Now, uploaded: true);

        var shell = CreateShell();

        Assert.Equal(1, shell.MatchCount);
        Assert.Equal(1, shell.UnuploadedShortCount);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public async Task NeedsSetup_when_ffmpeg_or_save_root_is_missing(bool ffmpeg, bool hasSaveRoot, bool expected)
    {
        if (hasSaveRoot)
        {
            _settings.SaveRoot = _dir;
        }

        var shell = CreateShell(ffmpeg);
        await shell.InitializeAsync();

        Assert.Equal(expected, shell.NeedsSetup);
    }

    // ---- ジョブ ----

    [Fact]
    public async Task ActiveJobs_lists_running_before_queued()
    {
        var shell = CreateShell();
        var release = new TaskCompletionSource();
        var started = new CountdownEvent(2);
        var analyzeA = Enqueue(JobKind.Analyze, "a", release, started);
        var analyzeB = Enqueue(JobKind.Analyze, "b", release, started);
        var save = Enqueue(JobKind.Save, "c", release, started);

        Assert.True(started.Wait(Timeout));
        Assert.Equal([analyzeA, save, analyzeB], shell.ActiveJobs);
        Assert.Equal([analyzeA, save], shell.TopJobs);
        Assert.Equal("処理中のジョブ 3 件", shell.JobSummaryText);
        Assert.Equal("ほか 1 件", shell.HiddenJobsText);

        release.SetResult();
        await Task.WhenAll(analyzeA.Completion, analyzeB.Completion, save.Completion).WaitAsync(Timeout);
        Assert.Empty(shell.ActiveJobs);
        Assert.Equal("処理中のジョブはありません", shell.JobSummaryText);
    }

    [Fact]
    public async Task Completed_job_shows_toast_with_link_to_result_page()
    {
        var shell = CreateShell();

        var job = _host.Jobs.Enqueue(JobKind.Save, "保存", "rec（2 試合）", ["k"], _ => Task.FromResult<object?>(null));
        await job.Completion.WaitAsync(Timeout);

        Assert.NotNull(shell.Toast);
        Assert.False(shell.Toast.IsError);
        Assert.Equal("ライブラリで見る", shell.Toast.ActionLabel);
        shell.RunToastActionCommand.Execute(null);
        Assert.Equal(ShellPage.Library, shell.CurrentPage);
        Assert.Null(shell.Toast);
    }

    [Fact]
    public async Task Failed_job_is_notified_even_when_completion_notice_is_off()
    {
        var shell = CreateShell();
        shell.NotifyOnJobComplete = false;
        Assert.False(_settings.NotifyOnJobComplete);
        Assert.Equal(1, _saves);

        var ok = _host.Jobs.Enqueue(JobKind.Save, "保存", "a", ["a"], _ => Task.FromResult<object?>(null));
        await ok.Completion.WaitAsync(Timeout);
        Assert.Null(shell.Toast);

        var failed = _host.Jobs.Enqueue(JobKind.Save, "保存", "b", ["b"], _ => throw new IOException("disk"));
        await failed.Completion.WaitAsync(Timeout);

        Assert.NotNull(shell.Toast);
        Assert.True(shell.Toast.IsError);
        Assert.Equal(1, shell.UnseenFailureCount);
        shell.RunToastActionCommand.Execute(null);
        Assert.True(shell.IsJobPanelOpen);
        Assert.Equal(0, shell.UnseenFailureCount);
    }

    [Fact]
    public async Task RetryJob_runs_the_failed_job_again()
    {
        var shell = CreateShell();
        var attempts = 0;
        var job = _host.Jobs.Enqueue(JobKind.Save, "保存", "a", ["a"], _ =>
            ++attempts == 1 ? throw new IOException("disk") : Task.FromResult<object?>(null));
        await job.Completion.WaitAsync(Timeout);
        var retried = new TaskCompletionSource<Job>();
        _host.Jobs.JobFinished += (_, finished) => retried.TrySetResult(finished);

        shell.RetryJobCommand.Execute(job);
        var second = await retried.Task.WaitAsync(Timeout);

        Assert.Equal(2, attempts);
        Assert.NotSame(job, second);
        Assert.Equal(JobState.Completed, second.State);
    }

    // ---- 終了 ----

    [Fact]
    public void TryExit_closes_immediately_without_work()
    {
        var shell = CreateShell();

        Assert.True(shell.TryExit());
        Assert.False(shell.IsExitConfirmOpen);
    }

    [Fact]
    public void TryExit_asks_when_reviews_are_pending()
    {
        var shell = CreateShell();
        shell.PendingReviewCount = 2;

        Assert.False(shell.TryExit());
        Assert.True(shell.IsExitConfirmOpen);
        Assert.Contains("確認待ちの録画が 2 件", shell.ExitMessage);
        Assert.Equal("終了する", shell.ExitNowLabel);
    }

    [Fact]
    public async Task ExitAfterJobs_closes_when_the_last_job_finishes()
    {
        var shell = CreateShell();
        var closed = new TaskCompletionSource();
        shell.CloseRequested += (_, _) => closed.TrySetResult();
        var release = new TaskCompletionSource();
        var started = new CountdownEvent(1);
        Enqueue(JobKind.Analyze, "a", release, started);
        Assert.True(started.Wait(Timeout));

        Assert.False(shell.TryExit());
        Assert.Equal("中止して終了", shell.ExitNowLabel);
        shell.ExitAfterJobsCommand.Execute(null);
        Assert.True(shell.IsWaitingToExit);
        Assert.False(closed.Task.IsCompleted);

        release.SetResult();
        await closed.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task ExitCancelingJobs_cancels_running_jobs_then_closes()
    {
        var shell = CreateShell();
        var closed = new TaskCompletionSource();
        shell.CloseRequested += (_, _) => closed.TrySetResult();
        var started = new CountdownEvent(1);
        var job = _host.Jobs.Enqueue(JobKind.Analyze, "解析", "a", ["a"], async context =>
        {
            started.Signal();
            await Task.Delay(Timeout, context.Token);
            return null;
        });
        Assert.True(started.Wait(Timeout));
        Assert.False(shell.TryExit());

        await shell.ExitCancelingJobsCommand.ExecuteAsync(null);

        Assert.True(closed.Task.IsCompleted);
        Assert.Equal(JobState.Canceled, job.State);
        Assert.False(shell.TryExit()); // 終了処理中は重ねて確認しない
    }

    private Job Enqueue(JobKind kind, string target, TaskCompletionSource release, CountdownEvent started) =>
        _host.Jobs.Enqueue(kind, kind.ToString(), target, [target], async _ =>
        {
            if (!started.IsSet)
            {
                started.Signal();
            }

            await release.Task;
            return null;
        });
}
