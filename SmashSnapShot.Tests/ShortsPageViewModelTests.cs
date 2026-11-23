using System.IO;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>ショート一覧（SCR-18）と YouTube に投稿（SCR-11）の検証（TC-11e）。</summary>
public sealed class ShortsPageViewModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private long _matchId;
    private long _postedId;
    private long _draftId;

    public ShortsPageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _settings.SaveRoot = _dir;
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
        _shell = new ShellViewModel(_host, () => Task.FromResult(true));
    }

    public void Dispose()
    {
        _host.Jobs.ShutdownAsync(Timeout).GetAwaiter().GetResult();
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    // 試合 1 件と、そのショート 2 本（投稿済み 1・未投稿 1）
    private ShortsPageViewModel Create()
    {
        var recorded = new DateTime(2026, 10, 10, 17, 17, 41);
        _matchId = _host.Matches!.SaveMatch(
            new RecordingEntry(Path.Combine(_dir, "rec.mp4"), "rec", recorded, RecordingDateSource.CreationTime),
            new MatchEntry(52, 300, 480, 180, recorded.AddSeconds(300), Path.Combine(_dir, "rec_052.mp4"), null,
                new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 16_358_470, InfoSource.Auto, "プリン", "ダークサムス", InfoSource.Auto)));
        _postedId = _host.Shorts!.Add(_matchId, File(Path.Combine(_dir, "posted.mp4")), null, recorded.AddDays(1));
        _host.Shorts.SetUploaded(_postedId, true, recorded.AddDays(1), "https://example.invalid/v");
        _draftId = _host.Shorts.Add(_matchId, File(Path.Combine(_dir, "draft.mp4")), null, recorded.AddDays(2));
        var page = _shell.ShortsPage;
        page.OnShown();
        return page;
    }

    private static string File(string path)
    {
        System.IO.File.WriteAllBytes(path, []);
        return path;
    }

    private ShortTileViewModel Tile(ShortsPageViewModel page, long id) => page.Tiles.Single(t => t.Record?.Id == id);

    // ---- 段階的表示（TC-25e・PRC-22 (4)） ----

    [Fact]
    public void Tiles_show_loading_until_the_shorts_are_read()
    {
        var page = Create();
        var painted = new List<(bool Loading, int Tiles)>();
        page.Loader = new StagedLoader(null, () =>
        {
            painted.Add((page.IsTilesLoading, page.Tiles.Count));
            return Task.CompletedTask;
        });
        _host.Shorts!.Add(_matchId, File(Path.Combine(_dir, "third.mp4")), null, DateTime.Now);

        page.Refresh();

        Assert.Equal([(true, 2)], painted); // 読み込み中の印を描いてから読む
        Assert.False(page.IsTilesLoading);
        Assert.Equal(3, page.Tiles.Count);
    }

    // ---- 一覧（SCR-18） ----

    [Fact]
    public void Lists_shorts_with_counts_and_filters_by_state()
    {
        var page = Create();

        Assert.Equal(["すべて 2", "未投稿 1", "書き出し中 0", "投稿済み 1"], [page.AllText, page.NotUploadedText, page.RenderingText, page.UploadedText]);
        Assert.All(page.Tiles, t => Assert.Equal("ダークサムス戦", t.Name));

        page.Filter = ShortsFilter.NotUploaded;
        Assert.Equal(_draftId, Assert.Single(page.Tiles).Record!.Id);
        Assert.Equal("未投稿", page.Tiles[0].StateLabel);

        page.Filter = ShortsFilter.Rendering;
        Assert.True(page.IsFilteredEmpty);
    }

    [Fact]
    public async Task Rendering_jobs_appear_as_tiles_until_finished()
    {
        var page = Create();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var job = _host.Jobs.Enqueue(JobKind.Render, "ショート書き出し", "マリオ戦", ["out.mp4"], async _ =>
        {
            started.SetResult();
            await release.Task;
            return null;
        });
        await started.Task.WaitAsync(Timeout);

        var rendering = Assert.Single(page.Tiles, t => t.IsRendering);
        Assert.Equal("マリオ戦", rendering.Name);
        Assert.Equal("書き出し中 1", page.RenderingText);

        release.SetResult();
        await job.Completion.WaitAsync(Timeout);
        Assert.DoesNotContain(page.Tiles, t => t.IsRendering);
    }

    // ---- お気に入り（TC-11f） ----

    [Fact]
    public async Task Star_toggles_favorite_without_selecting_and_filter_shows_only_favorites()
    {
        var page = Create();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var job = _host.Jobs.Enqueue(JobKind.Render, "ショート書き出し", "マリオ戦", ["out.mp4"], async _ =>
        {
            started.SetResult();
            await release.Task;
            return null;
        });
        await started.Task.WaitAsync(Timeout);
        Assert.False(Assert.Single(page.Tiles, t => t.IsRendering).CanFavorite); // 書き出し中は星を出さない

        page.ToggleFavoriteCommand.Execute(Tile(page, _draftId));

        var draft = Tile(page, _draftId);
        Assert.Equal(("★", "お気に入りから外す"), (draft.FavoriteGlyph, draft.FavoriteActionText));
        Assert.Equal("☆", Tile(page, _postedId).FavoriteGlyph);
        Assert.Null(page.Selected);
        Assert.True(_host.Shorts!.List().Single(s => s.Id == _draftId).Favorite);

        page.FavoritesOnly = true;
        Assert.Equal(_draftId, Assert.Single(page.Tiles).Record!.Id); // 書き出し中・お気に入りでないショートは出さない
        page.Filter = ShortsFilter.Uploaded;
        Assert.True(page.IsFilteredEmpty); // 状態の切替と組み合わせて効く
        Assert.Equal("この状態のお気に入りのショートはありません", page.FilteredEmptyText);
        page.Filter = ShortsFilter.All;

        page.ToggleFavoriteCommand.Execute(page.Tiles[0]); // 絞り込み中に外しても、読み直すまでは残る
        Assert.Single(page.Tiles);
        page.Refresh();
        Assert.Empty(page.Tiles);

        release.SetResult();
        await job.Completion.WaitAsync(Timeout);
    }

    [Fact]
    public void Upload_state_can_be_switched_by_hand()
    {
        var page = Create();
        page.Select(Tile(page, _draftId));
        Assert.True(page.CanMarkUploaded);

        page.SetUploadedCommand.Execute(true);

        Assert.True(Tile(page, _draftId).IsUploaded);
        Assert.Equal(_draftId, page.Selected?.Record?.Id);
        Assert.True(page.CanMarkNotUploaded);
        Assert.Equal(0, _shell.UnuploadedShortCount);
    }

    [Fact]
    public async Task Remove_asks_and_can_move_the_file_to_the_recycle_bin()
    {
        var page = Create();
        var recycled = new List<string>();
        page.RecycleFile = recycled.Add;
        page.Select(Tile(page, _draftId));

        var removing = page.RemoveCommand.ExecuteAsync(null);
        page.Prompt!.IsOptionChecked = true;
        page.AnswerPromptCommand.Execute("remove");
        await removing.WaitAsync(Timeout);

        Assert.DoesNotContain(page.Tiles, t => t.Record?.Id == _draftId);
        Assert.Equal([Path.Combine(_dir, "draft.mp4")], recycled);
    }

    [Fact]
    public void OpenMatch_selects_the_match_in_the_library()
    {
        var page = Create();
        page.Select(Tile(page, _postedId));

        page.OpenMatchCommand.Execute(null);

        Assert.Equal(ShellPage.Library, _shell.CurrentPage);
        Assert.Equal(_matchId, _shell.LibraryPage.SelectedMatch?.Record.Id);
    }

    // ---- YouTube に投稿（SCR-11） ----

    [Fact]
    public void Upload_opens_a_draft_made_from_the_match()
    {
        var page = Create();
        page.Select(Tile(page, _draftId));

        page.UploadCommand.Execute(null);

        var dialog = page.UploadDialog!;
        Assert.Equal("【スマブラSP】プリン vs ダークサムス 勝利｜世界戦闘力 1635 万 #shorts", dialog.Title);
        Assert.Equal(["スマブラSP", "shorts", "プリン", "ダークサムス"], dialog.Tags);
        Assert.True(dialog.PrivacyLocked);
        Assert.Equal(YouTubePrivacy.Unlisted, dialog.Privacy);
    }

    [Fact]
    public void Draft_validates_title_and_manages_tags()
    {
        var page = Create();
        page.Select(Tile(page, _draftId));
        page.UploadCommand.Execute(null);
        var dialog = page.UploadDialog!;
        dialog.IsAuthorized = true;

        dialog.Title = " ";
        Assert.NotNull(dialog.TitleError);
        Assert.False(dialog.UploadCommand.CanExecute(null));
        dialog.Title = "テスト";
        Assert.True(dialog.UploadCommand.CanExecute(null));

        dialog.NewTag = "#VIP";
        dialog.AddTagCommand.Execute(null);
        dialog.NewTag = "vip";
        dialog.AddTagCommand.Execute(null);
        Assert.Equal(1, dialog.Tags.Count(t => t == "VIP"));
        dialog.RemoveTagCommand.Execute("shorts");
        Assert.DoesNotContain("shorts", dialog.Tags);
    }

    [Fact]
    public void Upload_queues_a_job_with_the_confirmed_draft_and_closes()
    {
        var page = Create();
        page.Select(Tile(page, _draftId));
        page.UploadCommand.Execute(null);
        var dialog = page.UploadDialog!;
        dialog.IsAuthorized = true;
        YouTubeUploadMetadata? sent = null;
        dialog.CreateUpload = (id, path, metadata) =>
        {
            sent = metadata;
            return ([$"short:{id}"], _ => Task.FromResult<object?>(null));
        };

        dialog.Description = "説明";
        dialog.UploadCommand.Execute(null);

        Assert.Null(page.UploadDialog);
        Assert.Equal(("説明", YouTubePrivacy.Unlisted), (sent!.Description, sent.Privacy));
        Assert.Contains("ダークサムス", sent.Tags);
    }

    [Fact]
    public async Task Connect_reports_success_and_failure()
    {
        var page = Create();
        page.Select(Tile(page, _draftId));
        page.UploadCommand.Execute(null);
        var dialog = page.UploadDialog!;
        dialog.IsAuthorized = false;

        dialog.Authorize = _ => throw new InvalidOperationException("拒否");
        await dialog.ConnectCommand.ExecuteAsync(null);
        Assert.False(dialog.IsAuthorized);
        Assert.NotNull(dialog.ConnectError);

        dialog.Authorize = _ => Task.FromResult("token");
        await dialog.ConnectCommand.ExecuteAsync(null);
        Assert.True(dialog.IsAuthorized);
        Assert.Null(dialog.ConnectError);
    }
}
