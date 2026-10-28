using System.IO;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>
/// 取り込み結果の確認（SCR-15）の検証: 既定の選択範囲・件数・試合情報の修正・保存の計画（同名・容量）・保存後の状態・
/// 検出の調整（TC-04c）。
/// </summary>
public sealed class ReviewPageViewModelTests : IDisposable
{
    private const int MatchCount = 16;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly DateTime RecordedAt = new(2026, 10, 11, 20, 37, 45);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private readonly List<DetectionParameters> _analyzedWith = [];
    private IReadOnlyList<SaveItem>? _savedItems;
    private Func<SaveItem, bool> _saveFails = _ => false;

    public ReviewPageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _settings.SaveRoot = Directory.CreateDirectory(Path.Combine(_dir, "保存先")).FullName;
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
        _shell = new ShellViewModel(_host, () => Task.FromResult(true));
        _shell.ImportPage.CreateAnalysis = (path, parameters) => _ =>
        {
            _analyzedWith.Add(parameters);
            return Task.FromResult<object?>(FakeAnalysis(path));
        };
    }

    public void Dispose()
    {
        // 終わっていないジョブ（完了の通知で DB を読む）を待ってから DB を閉じる
        _host.Jobs.ShutdownAsync(Timeout).GetAwaiter().GetResult();
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    private async Task<(ImportItemViewModel Item, ReviewPageViewModel Review)> OpenAsync()
    {
        var video = Path.Combine(_dir, "2026-10-11 20-37-45.mp4");
        File.WriteAllBytes(video, new byte[4096]);
        await _shell.ImportPage.AddFilesAsync([video]);
        var item = _shell.ImportPage.SessionItems[0];
        await item.Job!.Completion.WaitAsync(Timeout);
        _shell.OpenReview(item);
        var review = item.Review!;
        review.FreeSpace = _ => long.MaxValue;
        review.CreateSave = (analysis, items) =>
        {
            _savedItems = items;
            return _ =>
            {
                var saved = new List<long>();
                var failures = new List<SaveFailure>();
                foreach (var i in items)
                {
                    if (_saveFails(i))
                    {
                        failures.Add(new SaveFailure(i.Segment.MatchNo ?? 0, i.TargetPath, "書き出しに失敗しました。"));
                        continue;
                    }

                    saved.Add(_host.Matches!.SaveMatch(analysis.Recording, new MatchEntry(i.Segment.MatchNo!.Value, i.Segment.StartSec,
                        i.Segment.EndSec, i.Segment.DurationSec, RecordedAt.AddSeconds(i.Segment.StartSec), i.TargetPath, null, i.Info)));
                }

                return Task.FromResult<object?>(new SaveOutcome(saved, failures));
            };
        };
        return (item, review);
    }

    // ---- 開いたとき・件数 ----

    [Fact]
    public async Task Opens_with_every_match_in_range_and_selected()
    {
        var (_, review) = await OpenAsync();

        Assert.Equal(MatchCount, review.VisibleSegments.Count); // 前の方の試合も見落とさない
        Assert.All(review.VisibleSegments, s => Assert.True(s.IsMatch));
        Assert.StartsWith("#001〜#016", review.RangeText);
        Assert.Equal("プリン vs マリオ", review.VisibleSegments[0].FightersLabel);
        Assert.Equal(MatchCount, review.SelectedCount);
        Assert.Equal("16 試合を保存", review.SaveButtonText);
        Assert.Equal((7, 8, 1), (review.SelectedWins, review.SelectedLosses, review.SelectedUnknown));
        Assert.Equal(Path.Combine(_settings.SaveRoot!, "カット", "2026", "10", "11"), review.SaveFolderText);
        Assert.Equal("2026-10-11 20-37-45_001_16000000_W.mp4", review.FileNameExample);
    }

    [Fact]
    public async Task Summary_names_the_matches_that_could_not_be_judged()
    {
        var (_, review) = await OpenAsync();
        Assert.Equal("1 試合は判定できず（#005）", review.OutcomeStatusText);
        Assert.Equal("自動で判定 ✓", review.MyFighterStatusText);

        foreach (var segment in review.Segments.Where(s => s.IsMatch).Take(4))
        {
            segment.MyFighter = null;
        }

        Assert.Equal("4 試合は判定できず（#001・#002・#003 ほか）", review.MyFighterStatusText);
        Assert.False(review.IsMyFighterComplete);
        Assert.Equal("？ vs マリオ", review.Segments.First(s => s.IsMatch).FightersLabel);
    }

    [Fact]
    public async Task Checks_and_outcome_edits_update_the_summary()
    {
        var (_, review) = await OpenAsync();
        var unknown = review.Segments.Single(s => s.Outcome == MatchOutcome.Unknown);

        review.Segments.First(s => s.IsMatch).IsSelected = false;
        Assert.Equal("15 試合を保存", review.SaveButtonText);

        unknown.SetOutcomeCommand.Execute(MatchOutcome.Win);
        Assert.Equal(0, review.SelectedUnknown);
        Assert.Equal(InfoSource.Manual, unknown.Info.OutcomeSource);
        Assert.Equal(InfoSource.Auto, review.Segments.First(s => s.IsMatch).Info.OutcomeSource);

        review.ClearAllCommand.Execute(null);
        Assert.Equal(0, review.SelectedCount);
        Assert.False(review.SaveCommand.CanExecute(null));
        review.SelectAllCommand.Execute(null);
        Assert.Equal(MatchCount, review.SelectedCount);
    }

    [Fact]
    public async Task Invalid_gsp_blocks_saving_until_fixed()
    {
        var (_, review) = await OpenAsync();
        var segment = review.Segments.First(s => s.IsMatch);

        segment.GspText = "123";
        Assert.True(segment.HasGspError);
        Assert.False(review.CanSave);

        segment.GspText = "16,358,470";
        Assert.False(segment.HasGspError);
        Assert.True(review.CanSave);
        Assert.Equal((16358470L, InfoSource.Manual), (segment.Info.Gsp, segment.Info.GspSource));

        segment.GspText = "";
        Assert.Equal((null, (InfoSource?)null), (segment.Info.Gsp, segment.Info.GspSource));
    }

    [Fact]
    public async Task My_fighter_can_be_fixed_for_all_matches()
    {
        var (_, review) = await OpenAsync();

        review.ApplyMyFighterToAllCommand.Execute("カービィ");

        Assert.All(review.Segments.Where(s => s.IsMatch), s => Assert.Equal(("カービィ", InfoSource.Manual), (s.Info.MyFighter, s.Info.FighterSource)));
    }

    // ---- 帯 ----

    [Fact]
    public async Task Clicking_a_segment_outside_the_range_moves_the_range_to_it()
    {
        var (_, review) = await OpenAsync();
        var first = review.Segments.First(s => s.IsMatch);
        var length = review.SelectionEnd - review.SelectionStart;

        review.FocusSegment(first);

        Assert.Contains(first, review.VisibleSegments);
        Assert.Same(first, review.FocusedSegment);
        Assert.Equal(length, review.SelectionEnd - review.SelectionStart, precision: 6);
    }

    [Fact]
    public async Task Zoom_narrows_and_widens_the_view_within_the_recording()
    {
        var (_, review) = await OpenAsync();

        review.ZoomInCommand.Execute(null);
        Assert.Equal(review.TotalSeconds / 2, review.ViewEnd - review.ViewStart, precision: 6);
        Assert.InRange(review.ViewStart, 0, review.TotalSeconds);

        review.ZoomOutCommand.Execute(null);
        review.ZoomOutCommand.Execute(null);
        Assert.Equal((0, review.TotalSeconds), (review.ViewStart, review.ViewEnd));
    }

    // ---- 保存 ----

    [Fact]
    public async Task Save_queues_the_job_returns_to_import_and_marks_the_recording_saved()
    {
        var (item, review) = await OpenAsync();

        await review.SaveCommand.ExecuteAsync(null);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Null(_shell.DetailPage);
        Assert.Equal(ShellPage.Import, _shell.CurrentPage);
        Assert.Equal(MatchCount, _savedItems!.Count);
        Assert.All(_savedItems, i => Assert.StartsWith(review.SaveFolderText, i.TargetPath));
        Assert.Equal(ImportState.Saved, item.State);
        Assert.Equal("16 試合（7 勝 8 敗 1 判定不可）", item.SummaryText);
        Assert.NotNull(item.RecordingId);
        Assert.Null(item.Analysis);
        Assert.Equal(MatchCount, _host.Matches!.Count());
    }

    [Fact]
    public async Task Non_matches_shown_and_checked_are_numbered_after_the_last_match()
    {
        var (_, review) = await OpenAsync();
        review.ShowNonMatches = true;
        review.ClearAllCommand.Execute(null);
        var nonMatches = review.Segments.Where(s => !s.IsMatch).Take(2).ToList();
        nonMatches.ForEach(s => s.IsSelected = true);

        await review.SaveCommand.ExecuteAsync(null);

        Assert.Equal([MatchCount + 1, MatchCount + 2], _savedItems!.Select(i => i.Segment.MatchNo!.Value));
    }

    [Fact]
    public async Task Partial_failure_returns_to_review_with_saved_matches_marked()
    {
        var (item, review) = await OpenAsync();
        _saveFails = i => i.Segment.MatchNo == 3;

        await review.SaveCommand.ExecuteAsync(null);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Equal(ImportState.PendingReview, item.State);
        Assert.Contains("1 試合は保存できませんでした", item.SummaryText);
        _shell.OpenReview(item);
        Assert.Same(review, item.Review);
        Assert.Equal(MatchCount - 1, review.SavedCount);
        Assert.Equal(1, review.SelectedCount);
        Assert.False(review.Segments.Single(s => s.Segment.MatchNo == 1).CanEdit);
    }

    [Fact]
    public async Task Same_name_files_ask_for_a_policy_and_rename()
    {
        var (_, review) = await OpenAsync();
        var folder = Directory.CreateDirectory(review.SaveFolderText).FullName;
        File.WriteAllBytes(Path.Combine(folder, review.FileNameExample), []);

        var saving = review.SaveCommand.ExecuteAsync(null);
        Assert.Equal("保存先に同じ名前のファイルが 1 件あります", review.Prompt?.Title);
        review.AnswerPromptCommand.Execute(nameof(ConflictPolicy.Rename));
        await saving.WaitAsync(Timeout);

        Assert.Equal(MatchCount, _savedItems!.Count);
        Assert.Contains(_savedItems, i => Path.GetFileName(i.TargetPath) == "2026-10-11 20-37-45 (2)_001_16000000_W.mp4");
    }

    [Fact]
    public async Task Low_free_space_warns_and_can_be_cancelled()
    {
        var (item, review) = await OpenAsync();
        review.FreeSpace = _ => 1;

        var saving = review.SaveCommand.ExecuteAsync(null);
        Assert.Equal("空き容量が足りない可能性があります", review.Prompt?.Title);
        review.AnswerPromptCommand.Execute(null);
        await saving.WaitAsync(Timeout);

        Assert.Null(_savedItems);
        Assert.Equal(ImportState.PendingReview, item.State);
        Assert.Same(review, _shell.DetailPage);
    }

    [Fact]
    public async Task Reanalyze_uses_the_chosen_profile_and_discards_the_review()
    {
        var (item, review) = await OpenAsync();

        var asking = review.ReanalyzeCommand.ExecuteAsync(null);
        review.AnswerPromptCommand.Execute(nameof(DetectionProfile.SilenceOnly));
        await asking.WaitAsync(Timeout);
        await item.Job!.Completion.WaitAsync(Timeout);

        Assert.Equal(2, _analyzedWith.Count);
        Assert.False(_analyzedWith[1].BlackEnabled);
        Assert.Null(_shell.DetailPage);
        Assert.Equal(ImportState.PendingReview, item.State);
        Assert.NotSame(review, item.Review ?? review.Item.Review);
    }

    // 試合以外（10 秒）と試合（90 秒）が交互に 16 組。勝ち負けが交互で、#005 だけ判定不可。
    private static AnalysisResult FakeAnalysis(string path)
    {
        var segments = new List<AnalyzedSegment>();
        for (var i = 0; i < MatchCount; i++)
        {
            var at = i * 100.0;
            segments.Add(new AnalyzedSegment(segments.Count, at, at + 10, false, null, "", MatchInfo.Empty));
            var no = i + 1;
            var outcome = no == 5 ? MatchOutcome.Unknown : no % 2 == 1 ? MatchOutcome.Win : MatchOutcome.Lose;
            segments.Add(new AnalyzedSegment(segments.Count, at + 10, at + 100, true, no, "",
                new MatchInfo(outcome, InfoSource.Auto, 16_000_000 + i, InfoSource.Auto, "プリン", "マリオ", InfoSource.Auto)));
        }

        var recording = new RecordingEntry(path, "2026-10-11 20-37-45", RecordedAt, RecordingDateSource.CreationTime,
            MatchCount * 100, 4096, File.GetLastWriteTime(path));
        return new AnalysisResult(recording, segments, DetectionProfiles.Defaults, new VideoProcessingService());
    }
}
