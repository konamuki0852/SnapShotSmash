using System.IO;
using System.Text.Json;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>
/// 試合ライブラリ（SCR-16）の検証: 期間・勝敗・相手キャラ・検索・録画での絞り込み、統計タイル、録画ごとの行、選択と詳細、
/// 試合情報の修正、判定し直す・外す、v1.x 取り込みの案内（TC-16h）。
/// </summary>
public sealed class LibraryPageViewModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private readonly DateTime _today = DateTime.Today;
    private long _recordingA;
    private long _recordingB;

    public LibraryPageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
    }

    public void Dispose()
    {
        _host.Jobs.ShutdownAsync(Timeout).GetAwaiter().GetResult();
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    // 今日の録画 A（勝ち マリオ・負け カービィ・判定不可 マリオ。#1 は投稿済みのショートあり）と、40 日前の録画 B（勝ち 2 つ クッパ）
    // 最後に作ったシェル（通知を確かめる）
    private ShellViewModel? _shell;

    private LibraryPageViewModel Create(bool seed = true)
    {
        if (seed)
        {
            var a = new RecordingEntry(Path.Combine(_dir, "rec_a.mp4"), "rec_a", _today.AddMinutes(1), RecordingDateSource.CreationTime);
            var a1 = Save(a, 1, MatchOutcome.Win, "マリオ", 16_000_000);
            Save(a, 2, MatchOutcome.Lose, "カービィ", 16_010_000);
            Save(a, 3, MatchOutcome.Unknown, "マリオ", 16_020_000);
            var b = new RecordingEntry(Path.Combine(_dir, "rec_b.mp4"), "rec_b", _today.AddDays(-40), RecordingDateSource.CreationTime);
            Save(b, 1, MatchOutcome.Win, "クッパ", 15_000_000, createFile: false);
            Save(b, 2, MatchOutcome.Win, "クッパ", 15_100_000, createFile: false);
            var shortId = _host.Shorts!.Add(a1, Path.Combine(_dir, "short1.mp4"), null, DateTime.Now);
            _host.Shorts.SetUploaded(shortId, true, DateTime.Now, "https://example.invalid/v");
            _recordingA = _host.Matches!.Get(a1)!.RecordingId;
            _recordingB = _host.Matches.List(new MatchQuery { Search = "クッパ" })[0].RecordingId;
        }

        var shell = new ShellViewModel(_host, () => Task.FromResult(true));
        _shell = shell;
        var page = shell.LibraryPage;
        page.SearchDelay = TimeSpan.Zero;
        page.OnShown();
        return page;
    }

    private long Save(RecordingEntry recording, int no, MatchOutcome outcome, string opponent, long gsp, bool createFile = true)
    {
        var name = FileNameBuilder.Build(null, recording.Name, no, gsp, outcome);
        var clip = Path.Combine(_dir, name);
        if (createFile)
        {
            File.WriteAllBytes(clip, []);
        }

        return _host.Matches!.SaveMatch(recording, new MatchEntry(no, no * 300, (no * 300) + 180, 180, recording.RecordedAt.AddSeconds(no * 300),
            clip, null, new MatchInfo(outcome, InfoSource.Auto, gsp, InfoSource.Auto, "プリン", opponent, InfoSource.Auto)));
    }

    // ---- 絞り込み・統計 ----

    [Fact]
    public void This_week_shows_todays_recording_with_stats_and_a_header_row()
    {
        var page = Create();

        Assert.Equal(3, page.Matches.Count);
        Assert.Equal("今週の試合", page.MatchesTileTitle);
        Assert.Equal((3, 1), (page.Summary.Matches, page.Summary.Sessions));
        Assert.Equal("50%", page.WinRateText);
        Assert.Equal("1 勝 1 敗 ・ 判定不可 1", page.RecordText);
        Assert.Equal("16,020,000", page.GspLatestText);
        Assert.StartsWith("▲ 20,000", page.GspChangeText);
        Assert.Equal("0 件", page.ShortCandidatesText); // 勝ちは #1 だけで、ショートがある
        Assert.Collection(page.Rows,
            row => Assert.Contains("1 勝 1 敗 1 判定不可", Assert.IsType<LibraryHeaderRow>(row).Summary),
            row => Assert.Equal(3, Assert.IsType<LibraryCardRow>(row).Cards.Count));
    }

    [Fact]
    public void Gsp_tile_and_trend_follow_selected_fighter_and_total_is_shown()
    {
        var c = new RecordingEntry(Path.Combine(_dir, "rec_c.mp4"), "rec_c", _today.AddMinutes(30), RecordingDateSource.CreationTime);
        _host.Matches!.SaveMatch(c, new MatchEntry(1, 0, 180, 180, c.RecordedAt, Path.Combine(_dir, "c1.mp4"), null,
            new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 9_000_000, InfoSource.Auto, "ピカチュウ", "マリオ", InfoSource.Auto, 11_800_000)));
        var page = Create();

        Assert.Equal(["ピカチュウ", "プリン"], page.GspFighterOptions); // 直近に使った順
        Assert.Equal("世界戦闘力（ピカチュウ）", page.GspTileTitle);
        Assert.Equal("9,000,000", page.GspLatestText);                // プリンの値は混ざらない
        Assert.Equal("11,800,000", page.TotalGspLatestText);

        page.SelectedGspFighter = "プリン";

        Assert.Equal("世界戦闘力（プリン）", page.GspTileTitle);
        Assert.Equal("16,020,000", page.GspLatestText);
        Assert.Equal([16_000_000d, 16_010_000d, 16_020_000d], page.TrendValues);
        Assert.True(page.TrendAxis is { } axis && axis.Bottom < 16_000_000 && axis.Top > 16_020_000); // 推移グラフの軸
        Assert.Null(page.TotalTrendAxis);                                                                // 総合の点が 1 つでは軸を出さない

        page.Refresh(); // 読み直しても選んだキャラを保つ
        Assert.Equal("プリン", page.SelectedGspFighter);
    }

    [Fact]
    public void Gsp_fighter_used_only_outside_the_period_can_be_chosen_from_the_tile()
    {
        var old = new RecordingEntry(Path.Combine(_dir, "rec_old.mp4"), "rec_old", _today.AddDays(-40), RecordingDateSource.CreationTime);
        _host.Matches!.SaveMatch(old, new MatchEntry(1, 0, 180, 180, old.RecordedAt, Path.Combine(_dir, "old1.mp4"), null,
            new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 12_000_000, InfoSource.Auto, "ピクオリ", "マリオ", InfoSource.Auto)));
        var page = Create(); // 今週はプリンだけ

        Assert.Contains("ピクオリ", page.GspFighterOptions); // 期間外に使ったキャラも選べる
        Assert.Equal("プリン", page.SelectedGspFighter);     // 既定は期間内で直近に世界戦闘力の分かるキャラ

        page.SelectGspFighterCommand.Execute("ピクオリ"); // 統計タイルの見出しから選ぶ

        Assert.Equal("世界戦闘力（ピクオリ）", page.GspTileTitle);
        Assert.Equal("—", page.GspLatestText);
        Assert.Equal("今週にピクオリの世界戦闘力の分かる試合がありません", page.GspTrendEmptyText);

        page.SelectedPeriod = page.PeriodOptions.First(p => p.Period == StatsPeriod.All);

        Assert.Equal("ピクオリ", page.SelectedGspFighter); // 期間を変えても選んだキャラを保つ
        Assert.Equal("12,000,000", page.GspLatestText);
    }

    [Fact]
    public void Star_toggles_favorite_without_selecting_and_filter_shows_only_favorites()
    {
        var page = Create();
        var first = page.Matches[0];
        var second = page.Matches[1];

        page.ToggleFavoriteCommand.Execute(first);
        page.ToggleFavoriteCommand.Execute(second); // 複数付けられる

        Assert.Equal(("★", "お気に入りから外す"), (first.FavoriteGlyph, first.FavoriteActionText));
        Assert.Equal(("☆", "お気に入りに登録"), (page.Matches[2].FavoriteGlyph, page.Matches[2].FavoriteActionText));
        Assert.Equal(0, page.SelectedCount); // 星を押してもカードは選ばれない
        Assert.True(_host.Matches!.Get(first.Record.Id)!.Favorite);

        page.FavoritesOnly = true;
        Assert.Equal(2, page.Matches.Count);
        Assert.True(page.HasFilters);

        var kept = page.Matches[0];
        page.ToggleFavoriteCommand.Execute(kept); // 絞り込み中に外しても、読み直すまではその場に残る
        Assert.False(kept.IsFavorite);
        Assert.Equal(2, page.Matches.Count);
        page.Refresh();
        Assert.Single(page.Matches);

        page.ClearFiltersCommand.Execute(null);
        Assert.False(page.FavoritesOnly);
        Assert.Equal(3, page.Matches.Count);
    }

    [Fact]
    public void All_period_groups_by_recording()
    {
        var page = Create();

        page.SelectedPeriod = page.PeriodOptions.Single(p => p.Period == StatsPeriod.All);

        Assert.Equal(5, page.Matches.Count);
        Assert.Equal(2, page.Rows.OfType<LibraryHeaderRow>().Count());
        Assert.Equal("5 試合", page.CountText);
    }

    [Fact]
    public void Outcome_opponent_and_search_filters_narrow_the_list()
    {
        var page = Create();

        page.Outcome = OutcomeFilter.Win;
        Assert.Single(page.Matches);
        page.Outcome = OutcomeFilter.All;

        Assert.Equal(["マリオ（2）", "カービィ（1）"], page.OpponentOptions.Select(o => o.Label));
        page.OpponentOptions.Single(o => o.Name == "マリオ").IsChecked = true;
        page.OpponentsChangedCommand.Execute(null);
        Assert.Equal(2, page.Matches.Count);
        Assert.Equal("マリオ", page.OpponentFilterText);

        page.ClearFiltersCommand.Execute(null);
        page.SelectedPeriod = page.PeriodOptions.Single(p => p.Period == StatsPeriod.All);
        page.Search = "クッパ";
        Assert.Equal(2, page.Matches.Count);
        Assert.True(page.HasFilters);
    }

    [Fact]
    public void Short_candidates_tile_filters_wins_without_shorts()
    {
        var page = Create();

        page.ShowShortCandidatesCommand.Execute(null);

        Assert.Empty(page.Matches);
        Assert.True(page.IsFilteredEmpty);
        Assert.False(page.IsLibraryEmpty);
    }

    [Fact]
    public void ShowRecording_lists_that_recording_regardless_of_period()
    {
        var page = Create();

        page.ShowRecording(_recordingB);

        Assert.Equal(2, page.Matches.Count);
        Assert.All(page.Matches, m => Assert.Equal(_recordingB, m.Record.RecordingId));
        Assert.NotNull(page.RecordingFilterText);
        page.ClearRecordingFilterCommand.Execute(null);
        Assert.Equal(5, page.Matches.Count);
    }

    [Fact]
    public void Stats_view_lists_fighters_and_a_row_filters_the_list()
    {
        var page = Create();

        page.View = LibraryView.Stats;
        Assert.Equal("マリオ", page.OpponentStats[0].Name);
        Assert.Single(page.MyFighterStats);
        Assert.Single(page.DailyStats);

        page.FilterByOpponentCommand.Execute("カービィ");
        Assert.Equal(LibraryView.Matches, page.View);
        Assert.Single(page.Matches);
    }

    [Fact]
    public void Empty_period_offers_all_periods()
    {
        var page = Create();
        page.SelectedPeriod = page.PeriodOptions.Single(p => p.Period == StatsPeriod.Today);
        page.Outcome = OutcomeFilter.All;
        _host.Matches!.Remove([.. page.Matches.Select(m => m.Record.Id)]);
        page.Refresh();

        Assert.True(page.IsFilteredEmpty);
        Assert.Equal("今日の試合はありません", page.EmptyMessage);
        page.ResolveEmptyCommand.Execute(null);
        Assert.Equal(StatsPeriod.All, page.SelectedPeriod.Period);
        Assert.Equal(2, page.Matches.Count);
    }

    [Fact]
    public void Empty_library_invites_to_import()
    {
        var page = Create(seed: false);

        Assert.True(page.IsLibraryEmpty);
        Assert.False(page.IsFilteredEmpty);
    }

    // ---- 選択と詳細 ----

    [Fact]
    public void Selecting_shows_details_and_multi_selection_counts()
    {
        var page = Create();
        var cards = page.Matches;

        page.Select(cards[2]);
        Assert.True(page.IsSingleSelection);
        Assert.Equal("マリオ戦", page.DetailTitle);
        Assert.Contains("（0:05:00〜）", page.DetailRecording);
        var shortItem = Assert.Single(page.SelectedShorts);
        Assert.Equal("投稿済み", shortItem.StateLabel);
        Assert.True(page.CreateShortCommand.CanExecute(null));

        page.Select(cards[0], toggle: true);
        Assert.True(page.IsMultiSelection);
        Assert.Equal("判定し直す（2 試合）", page.RejudgeText);

        page.Select(cards[0]);
        page.Select(cards[2], range: true);
        Assert.Equal(3, page.SelectedCount);
    }

    [Fact]
    public void Edited_info_renames_the_file_and_is_marked_manual()
    {
        var page = Create();
        var unknown = page.Matches.Single(m => m.Outcome == MatchOutcome.Unknown);
        page.Select(unknown);

        page.BeginEditCommand.Execute(null);
        page.Editor!.SetOutcomeCommand.Execute(MatchOutcome.Win);
        page.SaveEditCommand.Execute(null);

        var updated = _host.Matches!.Get(unknown.Record.Id)!;
        Assert.Equal((MatchOutcome.Win, InfoSource.Manual), (updated.Info.Outcome, updated.Info.OutcomeSource));
        Assert.EndsWith("_W.mp4", updated.ClipPath);
        Assert.True(File.Exists(updated.ClipPath));
        Assert.Null(page.Editor);
        Assert.Equal(updated.Id, page.SelectedMatch!.Record.Id);
    }

    [Fact]
    public void Invalid_gsp_is_not_saved()
    {
        var page = Create();
        page.Select(page.Matches[0]);
        page.BeginEditCommand.Execute(null);

        page.Editor!.GspText = "12";
        page.SaveEditCommand.Execute(null);

        Assert.NotNull(page.Editor);
        Assert.True(page.Editor.HasGspError);
    }

    [Fact]
    public async Task Rejudge_queues_a_job_for_selected_matches_with_files()
    {
        var page = Create();
        page.SelectedPeriod = page.PeriodOptions.Single(p => p.Period == StatsPeriod.All);
        IReadOnlyList<MatchRecord>? targets = null;
        page.CreateRejudge = t =>
        {
            targets = t;
            return (["k"], _ => Task.FromResult<object?>(null));
        };
        foreach (var card in page.Matches)
        {
            page.Select(card, toggle: true);
        }

        var finished = new TaskCompletionSource<Job>();
        _host.Jobs.JobFinished += (_, j) => finished.TrySetResult(j);
        var toasts = new List<string>();
        _shell!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Toast) && _shell.Toast is { } toast)
            {
                toasts.Add(toast.Message);
            }
        };

        page.RejudgeCommand.Execute(null);
        var job = await finished.Task.WaitAsync(Timeout);

        Assert.Equal(JobKind.Rejudge, job.Kind);
        Assert.Equal(3, targets!.Count); // 録画 B の 2 試合はファイルが無い
        Assert.StartsWith("判定し直しを始めました（3 試合）", toasts[0]); // 始めたことが分かる
    }

    [Fact]
    public async Task Rejudge_result_is_shown_without_reopening_the_page()
    {
        var page = Create();
        var unknown = page.Matches.Single(m => m.Outcome == MatchOutcome.Unknown);
        page.Select(unknown);
        page.CreateRejudge = t => (["k"], _ =>
        {
            _host.Matches!.UpdateInfo(t[0].Id, t[0].ClipPath, t[0].Info with { Outcome = MatchOutcome.Lose, OutcomeSource = InfoSource.Auto },
                DateTime.Now);
            return Task.FromResult<object?>(null);
        }
        );
        var finished = new TaskCompletionSource();
        _host.Jobs.JobFinished += (_, _) => finished.TrySetResult();

        page.RejudgeCommand.Execute(null);
        await finished.Task.WaitAsync(Timeout);

        Assert.Equal(MatchOutcome.Lose, page.Matches.Single(m => m.Record.Id == unknown.Record.Id).Outcome);
        Assert.Equal(MatchOutcome.Lose, page.SelectedMatch?.Outcome);
    }

    [Fact]
    public async Task Remove_asks_and_can_move_files_to_the_recycle_bin()
    {
        var page = Create();
        var recycled = new List<string>();
        page.RecycleFile = recycled.Add;
        page.Select(page.Matches[0]);
        page.Select(page.Matches[1], toggle: true);

        var removing = page.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("2 試合をライブラリから外します", page.Prompt?.Title);
        page.Prompt!.IsOptionChecked = true;
        page.AnswerPromptCommand.Execute("remove");
        await removing.WaitAsync(Timeout);

        Assert.Single(page.Matches);
        Assert.Equal(2, recycled.Count);
        Assert.Equal(3, _host.Matches!.Count());
    }

    [Fact]
    public async Task Remove_can_be_cancelled()
    {
        var page = Create();
        page.Select(page.Matches[0]);

        var removing = page.RemoveCommand.ExecuteAsync(null);
        page.AnswerPromptCommand.Execute(null);
        await removing.WaitAsync(Timeout);

        Assert.Equal(3, page.Matches.Count);
    }

    // ---- v1.x 取り込みの案内 ----

    [Fact]
    public void Import_notice_is_shown_once()
    {
        _host.Db!.SetMeta(V1Importer.SummaryKey, JsonSerializer.Serialize(new V1ImportSummary(198, 10, 3, 1, 0)));
        var page = Create(seed: false);

        Assert.StartsWith("v1.x の試合 198 件とショート 10 件を取り込みました（ファイルが見つからず取り込めなかったもの 3 件）", page.ImportNotice);
        page.DismissImportNoticeCommand.Execute(null);
        Assert.Null(page.ImportNotice);

        Assert.Null(Create(seed: false).ImportNotice);
    }

    // ---- 段階的表示（TC-25e・PRC-22 (4)） ----

    // 読み込み中の印（統計タイル・一覧・推移・総合・日ごと・相手キャラ別・自分キャラ別）を 0/1 で並べる
    private static string Flags(LibraryPageViewModel page) => string.Concat(
        new[] { page.IsSummaryLoading, page.IsListLoading, page.IsTrendLoading, page.IsTotalTrendLoading, page.IsDailyLoading, page.IsOpponentStatsLoading, page.IsMyFighterStatsLoading }
            .Select(f => f ? '1' : '0'));

    [Fact]
    public void Matches_view_shows_loading_then_fills_tiles_before_the_list()
    {
        var page = Create();
        var painted = new List<string>();
        page.Loader = new StagedLoader(null, () =>
        {
            painted.Add(Flags(page));
            return Task.CompletedTask;
        });

        page.Refresh();

        Assert.Equal(["1100000", "0100000"], painted); // 全部の印 → 統計タイルが入った
        Assert.Equal("0000000", Flags(page));
        Assert.Equal(3, page.Matches.Count);
    }

    [Fact]
    public void Stats_view_fills_each_stats_tile_in_order()
    {
        var page = Create();
        var painted = new List<string>();
        page.Loader = new StagedLoader(null, () =>
        {
            painted.Add(Flags(page));
            return Task.CompletedTask;
        });

        page.View = LibraryView.Stats;

        Assert.Equal(["1011111", "0011111", "0001111", "0000111", "0000011", "0000001"], painted);
        Assert.Equal("0000000", Flags(page));
        Assert.NotEmpty(page.OpponentStats);
    }

    [Fact]
    public void Older_load_is_discarded_when_a_newer_one_starts()
    {
        var page = Create();
        var paints = 0;
        page.Loader = new StagedLoader(null, () =>
        {
            if (++paints == 1)
            {
                page.Outcome = OutcomeFilter.Win; // 最初の読み込みの途中で絞り込みを変えた
            }

            return Task.CompletedTask;
        });

        page.Refresh();

        Assert.Equal(3, paints); // 古い読み込み 1 回＋新しい読み込み 2 回（古い方は続けない）
        Assert.All(page.Matches, m => Assert.Equal(MatchOutcome.Win, m.Outcome));
        Assert.Equal("0000000", Flags(page));
    }

    [Fact]
    public void ShowMatch_selects_the_match_once_the_list_is_in()
    {
        var page = Create();
        var id = _host.Matches!.List(new MatchQuery { Search = "カービィ" })[0].Id;
        page.Loader = new StagedLoader(null, () => Task.CompletedTask);

        page.ShowMatch(id);

        Assert.Equal(id, page.SelectedMatch?.Record.Id);
    }
}
