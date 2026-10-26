using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>取り込む（SCR-14）の振る舞いの検証: 準備の確認・形式の選別・解析ジョブと行の状態・取り込み直し・保存済みの行（TC-01a）。</summary>
public sealed class ImportPageViewModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private int _analyses;

    public ImportPageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _settings.SaveRoot = Directory.CreateDirectory(Path.Combine(_dir, "保存先")).FullName;
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
    }

    public void Dispose()
    {
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    // 解析ジョブの本体は偽物にする（勝ち 2・負け 1 の 3 試合と、試合以外 1 区間）
    private (ShellViewModel Shell, ImportPageViewModel Page) Create(bool ffmpeg = true, Func<string, object?>? analyze = null)
    {
        var shell = new ShellViewModel(_host, () => Task.FromResult(ffmpeg));
        shell.ImportPage.CreateAnalysis = (path, _) => _ =>
        {
            Interlocked.Increment(ref _analyses);
            return Task.FromResult(analyze is null ? FakeAnalysis(path) : analyze(path));
        };
        return (shell, shell.ImportPage);
    }

    private string Video(string name = "2026-10-11 20-37-45.mp4")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, new byte[2048]);
        return path;
    }

    [Fact]
    public async Task AddFiles_analyzes_each_video_and_waits_for_review()
    {
        var (shell, page) = Create();

        await page.AddFilesAsync([Video()]);
        var item = Assert.Single(page.Items);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Equal(ImportState.PendingReview, item.State);
        Assert.Equal("3 試合を検出（2 勝 1 敗）", item.SummaryText);
        Assert.NotNull(item.Analysis);
        Assert.True(item.CanReview);
        Assert.Equal(1, page.PendingReviewCount);
        Assert.Equal(1, shell.PendingReviewCount);
    }

    [Fact]
    public async Task Closing_the_app_discards_pending_analyses()
    {
        var (shell, page) = Create();
        await page.AddFilesAsync([Video()]);
        await page.Items[0].Job!.Completion.WaitAsync(Timeout);

        shell.OnClosed();

        Assert.Null(page.Items[0].Analysis);
    }

    [Fact]
    public async Task AddFiles_asks_for_setup_before_importing()
    {
        _settings.SaveRoot = null;
        var (shell, page) = Create();

        var video = Video();
        await page.AddFilesAsync([video]);

        Assert.Empty(page.Items);
        Assert.True(page.ShowSaveRootBanner);
        Assert.Equal([video], shell.FirstRunGuide?.PendingFiles);
        Assert.Equal(0, _analyses);
    }

    [Fact]
    public async Task Files_dropped_before_setup_are_imported_when_the_guide_finishes()
    {
        _settings.SaveRoot = null;
        var (shell, page) = Create();
        var video = Video();
        await page.AddFilesAsync([video]);
        var guide = shell.FirstRunGuide!;
        guide.PickFolder = _ => Path.Combine(_dir, "保存先");

        guide.ChooseSaveRootCommand.Execute(null);
        await guide.NextCommand.ExecuteAsync(null);
        Assert.Equal("取り込みをはじめる（1 件）", guide.NextLabel);
        await guide.NextCommand.ExecuteAsync(null);

        Assert.Null(shell.FirstRunGuide);
        await Assert.Single(page.Items).Job!.Completion.WaitAsync(Timeout);
        Assert.Equal(1, _analyses);
    }

    [Fact]
    public async Task AddFiles_skips_unsupported_or_missing_files()
    {
        var (shell, page) = Create();
        var text = Path.Combine(_dir, "memo.txt");
        File.WriteAllText(text, "");

        await page.AddFilesAsync([text, Path.Combine(_dir, "無い.mp4")]);

        Assert.Empty(page.Items);
        Assert.NotNull(shell.Toast);
        Assert.Contains("2 件", shell.Toast.Message);
    }

    [Fact]
    public async Task Failed_analysis_can_be_retried()
    {
        var fail = true;
        var (_, page) = Create(analyze: path => fail ? throw new IOException("読み込めない") : FakeAnalysis(path));
        await page.AddFilesAsync([Video()]);
        var item = page.Items[0];
        await item.Job!.Completion.WaitAsync(Timeout);
        Assert.Equal(ImportState.Failed, item.State);
        Assert.True(item.CanRetry);

        fail = false;
        page.RetryCommand.Execute(item);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Equal(ImportState.PendingReview, item.State);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task Same_video_pending_review_asks_before_reanalyzing()
    {
        var (shell, page) = Create();
        var video = Video();
        await page.AddFilesAsync([video]);
        var item = page.Items[0];
        await item.Job!.Completion.WaitAsync(Timeout);

        var adding = page.AddFilesAsync([video]);
        Assert.NotNull(page.DuplicatePrompt);
        page.ResolveDuplicateCommand.Execute(DuplicateChoice.OpenExisting);
        await adding.WaitAsync(Timeout);
        Assert.Same(item.Review, Assert.IsType<ReviewPageViewModel>(shell.DetailPage));
        Assert.Equal(1, _analyses);

        adding = page.AddFilesAsync([video]);
        page.ResolveDuplicateCommand.Execute(DuplicateChoice.Reanalyze);
        await adding.WaitAsync(Timeout);
        await item.Job!.Completion.WaitAsync(Timeout);
        Assert.Equal(2, _analyses);
        Assert.Single(page.Items);
        Assert.Equal(ImportState.PendingReview, item.State);
    }

    [Fact]
    public async Task Video_already_saved_asks_and_can_open_library()
    {
        var video = Video();
        SaveRecording(video, File.GetLastWriteTime(video));
        var (shell, page) = Create();
        Assert.Equal(ImportState.Saved, page.Items[0].State);

        var adding = page.AddFilesAsync([video]);
        Assert.Equal("保存済みの試合を見る", page.DuplicatePrompt?.OpenLabel);
        page.ResolveDuplicateCommand.Execute(DuplicateChoice.OpenExisting);
        await adding.WaitAsync(Timeout);

        Assert.Equal(ShellPage.Library, shell.CurrentPage);
        Assert.Equal(0, _analyses);
    }

    [Fact]
    public async Task Video_changed_since_saving_is_imported_without_asking()
    {
        var video = Video();
        SaveRecording(video, File.GetLastWriteTime(video).AddMinutes(-5));
        var (_, page) = Create();

        await page.AddFilesAsync([video]);
        await page.SessionItems[0].Job!.Completion.WaitAsync(Timeout);

        Assert.Null(page.DuplicatePrompt);
        Assert.Single(page.Items);
        Assert.True(page.Items[0].IsSession);
    }

    [Fact]
    public void Saved_recordings_are_listed_and_can_be_hidden()
    {
        SaveRecording(@"C:\録画\a.mp4", null, wins: 1, losses: 1);
        var (_, page) = Create();

        var row = Assert.Single(page.Items);
        Assert.Equal("a.mp4", row.FileName);
        Assert.Equal("2 試合（1 勝 1 敗）", row.SummaryText);
        Assert.True(row.CanOpenLibrary);

        page.RemoveCommand.Execute(row);
        Assert.Empty(page.Items);
        page.RefreshSaved();
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task Cancel_stops_the_analysis()
    {
        var started = new TaskCompletionSource();
        var (_, page) = Create();
        page.CreateAnalysis = (_, _) => async context =>
        {
            started.SetResult();
            await Task.Delay(Timeout, context.Token);
            return null;
        };
        await page.AddFilesAsync([Video()]);
        var item = page.Items[0];
        await started.Task.WaitAsync(Timeout);
        Assert.True(item.CanCancel);

        page.CancelCommand.Execute(item);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Equal(ImportState.Canceled, item.State);
        Assert.True(item.CanRetry);
    }

    private void SaveRecording(string path, DateTime? modified, int wins = 1, int losses = 0)
    {
        var recording = new RecordingEntry(path, Path.GetFileNameWithoutExtension(path), new DateTime(2026, 10, 11, 20, 37, 45),
            RecordingDateSource.CreationTime, 600, 2048, modified);
        var no = 0;
        foreach (var outcome in Enumerable.Repeat(MatchOutcome.Win, wins).Concat(Enumerable.Repeat(MatchOutcome.Lose, losses)))
        {
            no++;
            _host.Matches!.SaveMatch(recording, new MatchEntry(no, no * 100, (no * 100) + 60, 60, recording.RecordedAt,
                Path.Combine(_dir, $"clip_{Guid.NewGuid():N}.mp4"), null, new MatchInfo(Outcome: outcome)));
        }
    }

    private static AnalysisResult FakeAnalysis(string path)
    {
        var recording = new RecordingEntry(path, "rec", new DateTime(2026, 10, 11, 20, 37, 45), RecordingDateSource.CreationTime, 600, 2048,
            File.GetLastWriteTime(path));
        AnalyzedSegment Match(int index, int no, MatchOutcome outcome) =>
            new(index, index * 100, (index * 100) + 90, true, no, "", new MatchInfo(Outcome: outcome));
        return new AnalysisResult(recording,
        [
            Match(0, 1, MatchOutcome.Win),
            new AnalyzedSegment(1, 100, 110, false, null, "", MatchInfo.Empty),
            Match(2, 2, MatchOutcome.Lose),
            Match(3, 3, MatchOutcome.Win),
        ], DetectionProfiles.Defaults, new VideoProcessingService());
    }
}
