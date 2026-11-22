using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>録画・試合・ショートのリポジトリの検証（TC-16b, TC-16c, TC-16e）。</summary>
public sealed class LibraryRepositoryTests : IDisposable
{
    private static readonly DateTime Rec1 = new(2026, 10, 10, 17, 17, 41);
    private static readonly DateTime Rec2 = new(2026, 10, 12, 21, 0, 0);

    private readonly LibraryDb _db = LibraryDb.OpenInMemory();
    private readonly MatchRepository _matches;
    private readonly ShortRepository _shorts;

    public LibraryRepositoryTests()
    {
        _matches = new MatchRepository(_db);
        _shorts = new ShortRepository(_db);
    }

    public void Dispose() => _db.Dispose();

    // ---- 登録（TC-16b） ----

    [Fact]
    public void SaveMatch_groups_matches_by_recording_path_and_sets_played_at()
    {
        var a = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001.mp4"));
        var b = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(2, 300, @"C:\out\a_002.mp4"));
        var c = _matches.SaveMatch(Recording(@"G:\OBS\b.mp4", Rec2), Match(1, 10, @"C:\out\b_001.mp4", recordedAt: Rec2));

        var ma = _matches.Get(a)!;
        var mb = _matches.Get(b)!;
        Assert.Equal(ma.RecordingId, mb.RecordingId);
        Assert.NotEqual(ma.RecordingId, _matches.Get(c)!.RecordingId);
        Assert.Equal(Rec1.AddSeconds(60), ma.PlayedAt);
        Assert.Equal("a", ma.RecordingName);
    }

    [Fact]
    public void SaveMatch_resaving_same_clip_updates_row_and_keeps_shorted()
    {
        var id = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001.mp4"));
        _shorts.Add(id, @"C:\short\s1.mp4", null, Rec1);

        var again = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1),
            Match(1, 60, @"C:\out\a_001.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Manual)));

        Assert.Equal(id, again);
        var match = _matches.Get(id)!;
        Assert.Equal(MatchOutcome.Win, match.Info.Outcome);
        Assert.True(match.Shorted);
    }

    [Fact]
    public void SaveMatch_saving_same_match_under_another_name_repoints_the_row()
    {
        var id = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001.mp4"));

        var again = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001 (2).mp4"));

        Assert.Equal(id, again);
        Assert.Equal(@"C:\out\a_001 (2).mp4", _matches.Get(id)!.ClipPath);
    }

    [Fact]
    public void SaveMatch_without_path_groups_by_name_and_recorded_at()
    {
        var a = _matches.SaveMatch(Recording(null, Rec1, "old"), Match(1, null, @"C:\out\old_001.mp4"));
        var b = _matches.SaveMatch(Recording(null, Rec1, "old"), Match(2, null, @"C:\out\old_002.mp4"));
        var c = _matches.SaveMatch(Recording(null, Rec2, "old"), Match(1, null, @"C:\out\old2_001.mp4", recordedAt: Rec2));

        Assert.Equal(_matches.Get(a)!.RecordingId, _matches.Get(b)!.RecordingId);
        Assert.NotEqual(_matches.Get(a)!.RecordingId, _matches.Get(c)!.RecordingId);
        Assert.Equal(Rec1, _matches.Get(a)!.PlayedAt);
    }

    [Fact]
    public void UpdateInfo_changes_info_and_path_and_FindByClipPath_follows()
    {
        var id = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001.mp4"));
        var info = new MatchInfo(MatchOutcome.Lose, InfoSource.Manual, 16358470, InfoSource.Auto, "プリン", "マリオ", InfoSource.Manual);

        _matches.UpdateInfo(id, @"C:\out\a_001_16358470_L.mp4", info, Rec2);

        var updated = _matches.FindByClipPath(@"C:\out\a_001_16358470_L.mp4")!;
        Assert.Equal(id, updated.Id);
        Assert.Equal(info, updated.Info);
        Assert.Equal(Rec2, updated.UpdatedAt);
        Assert.Null(_matches.FindByClipPath(@"C:\out\a_001.mp4"));
        Assert.Throws<InvalidOperationException>(() => _matches.UpdateInfo(id + 99, "x", info, Rec2));
    }

    // ---- 絞り込み・並べ替え・検索（TC-16c） ----

    [Fact]
    public void List_filters_by_period_outcome_opponent_short_and_recording()
    {
        var ids = SeedVariedMatches();

        Assert.Equal(5, _matches.List(new MatchQuery()).Count);
        Assert.Equal(3, _matches.List(new MatchQuery { From = Rec1.Date, To = Rec1.Date.AddDays(1) }).Count);
        Assert.Equal([ids["win2"], ids["win1"]], Ids(new MatchQuery { Outcome = OutcomeFilter.Win }));
        Assert.Equal([ids["lose"]], Ids(new MatchQuery { Outcome = OutcomeFilter.Lose }));
        Assert.Equal([ids["unjudged"], ids["unknown"]], Ids(new MatchQuery { Outcome = OutcomeFilter.Unknown }));
        Assert.Equal([ids["lose"], ids["win2"]], Ids(new MatchQuery { Opponents = ["マリオ", "クッパ"] }));
        Assert.Equal([ids["win1"]], Ids(new MatchQuery { Short = ShortFilter.Made }));
        Assert.Equal(4, _matches.List(new MatchQuery { Short = ShortFilter.NotMade }).Count);
        var recording = _matches.Get(ids["win1"])!.RecordingId;
        Assert.Equal(3, _matches.List(new MatchQuery { RecordingId = recording }).Count);
    }

    [Fact]
    public void List_sorts_by_time_and_gsp_with_missing_gsp_last()
    {
        var ids = SeedVariedMatches();

        Assert.Equal(
            [ids["unjudged"], ids["unknown"], ids["lose"], ids["win2"], ids["win1"]],
            Ids(new MatchQuery()));
        Assert.Equal(
            [ids["win1"], ids["win2"], ids["lose"], ids["unknown"], ids["unjudged"]],
            Ids(new MatchQuery { Sort = MatchSort.OldestFirst }));
        Assert.Equal(
            [ids["lose"], ids["win2"], ids["win1"], ids["unjudged"], ids["unknown"]],
            Ids(new MatchQuery { Sort = MatchSort.GspHighFirst }));
        Assert.Equal(
            [ids["win1"], ids["win2"], ids["lose"], ids["unjudged"], ids["unknown"]],
            Ids(new MatchQuery { Sort = MatchSort.GspLowFirst }));
    }

    [Theory]
    [InlineData("マリ", new[] { "win2" })]
    [InlineData("プリン", new[] { "unjudged", "unknown", "lose", "win2", "win1" })]
    [InlineData("10/12", new[] { "unjudged", "unknown" })]
    [InlineData("2026/10/10", new[] { "lose", "win2", "win1" })]
    [InlineData("rec_b", new[] { "unjudged", "unknown" })]
    [InlineData("%", new string[0])]
    [InlineData("_", new[] { "unjudged", "unknown", "lose", "win2", "win1" })]
    [InlineData("c_b", new[] { "unjudged", "unknown" })]
    [InlineData("'; DROP TABLE matches; --", new string[0])]
    public void List_search_matches_fighters_recording_and_date_safely(string search, string[] expectedKeys)
    {
        var ids = SeedVariedMatches();

        Assert.Equal(expectedKeys.Select(k => ids[k]).ToArray(), Ids(new MatchQuery { Search = search }));
        Assert.Equal(5, _matches.List(new MatchQuery()).Count);
    }

    // ---- 外す・ショート（TC-16e） ----

    [Fact]
    public void Remove_deletes_matches_and_empty_recordings_and_unlinks_shorts()
    {
        var ids = SeedVariedMatches();
        var shortId = _shorts.List().Single(s => s.MatchId == ids["win1"]).Id;
        var recordingB = _matches.Get(ids["unknown"])!.RecordingId;

        _matches.Remove([ids["win1"], ids["unknown"], ids["unjudged"]]);

        Assert.Equal(2, _matches.List(new MatchQuery()).Count);
        Assert.Empty(_matches.List(new MatchQuery { RecordingId = recordingB }));
        var orphan = Assert.Single(_shorts.List());
        Assert.Equal(shortId, orphan.Id);
        Assert.Null(orphan.MatchId);
    }

    [Fact]
    public void Shorts_add_marks_match_and_remove_clears_only_when_no_other_short()
    {
        var id = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1), Match(1, 60, @"C:\out\a_001.mp4"));
        var first = _shorts.Add(id, @"C:\short\1.mp4", null, Rec1);
        var second = _shorts.Add(id, @"C:\short\2.mp4", null, Rec1.AddMinutes(1));
        Assert.True(_matches.Get(id)!.Shorted);

        _shorts.Remove(first);
        Assert.True(_matches.Get(id)!.Shorted);

        _shorts.Remove(second);
        Assert.False(_matches.Get(id)!.Shorted);
    }

    [Fact]
    public void Shorts_v1_flag_without_linked_short_is_kept_when_unrelated_short_removed()
    {
        var id = _matches.SaveMatch(Recording(null, Rec1, "old"), Match(1, null, @"C:\out\old_001.mp4") with { Shorted = true });
        var unlinked = _shorts.Add(null, @"C:\short\v1.mp4", null, Rec1, uploaded: true);

        _shorts.Remove(unlinked);

        Assert.True(_matches.Get(id)!.Shorted);
    }

    [Fact]
    public void Shorts_upload_state_counts_and_list_with_match_info()
    {
        var id = _matches.SaveMatch(Recording(@"G:\OBS\a.mp4", Rec1),
            Match(1, 60, @"C:\out\a_001.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Auto, OpponentFighter: "マリオ")));
        var posted = _shorts.Add(id, @"C:\short\1.mp4", @"C:\thumbs\1.jpg", Rec1);
        _shorts.Add(null, @"C:\short\2.mp4", null, Rec1.AddMinutes(5));

        _shorts.SetUploaded(posted, true, Rec2, "https://youtu.be/abc");

        Assert.Equal(new ShortCounts(2, 1, 1), _shorts.Count());
        var uploaded = Assert.Single(_shorts.List(UploadFilter.Uploaded));
        Assert.Equal(("マリオ", MatchOutcome.Win, "https://youtu.be/abc", Rec2), (uploaded.OpponentFighter, uploaded.Outcome, uploaded.VideoUrl, uploaded.UploadedAt));
        Assert.Equal(@"C:\short\2.mp4", Assert.Single(_shorts.List(UploadFilter.NotUploaded)).Path);

        _shorts.SetUploaded(posted, false);
        var reverted = _shorts.List().Single(s => s.Id == posted);
        Assert.False(reverted.Uploaded);
        Assert.Null(reverted.UploadedAt);
    }

    // ---- 取り込み画面の保存済みの行（TC-01a） ----

    [Fact]
    public void RecentRecordings_summarizes_recently_saved_recordings_newest_first()
    {
        SeedVariedMatches();

        var recent = _matches.RecentRecordings(DateTime.Now.AddDays(-1), 20);

        Assert.Equal(["rec_b", "rec_a"], recent.Select(r => r.Name));
        Assert.Equal((3, 2, 1), (recent[1].Matches, recent[1].Wins, recent[1].Losses));
        Assert.Equal((2, 0, 0), (recent[0].Matches, recent[0].Wins, recent[0].Losses));
        Assert.Equal(@"G:\OBS\rec_a.mp4", recent[1].Path);
        Assert.Single(_matches.RecentRecordings(DateTime.Now.AddDays(-1), 1));
        Assert.Empty(_matches.RecentRecordings(DateTime.Now.AddHours(1), 20));
    }

    [Fact]
    public void LatestGsp_returns_most_recent_known_value_before_the_time()
    {
        SeedVariedMatches(); // rec_a: プリン 16000000 → 16100000 → 16200000、rec_b（後の録画）は世界戦闘力なし

        Assert.Equal(16200000, _matches.LatestGsp(Rec2, "プリン"));                    // 後の録画からは、前の録画の最後の値
        Assert.Equal(16000000, _matches.LatestGsp(Rec1.AddSeconds(100), "プリン"));    // その時点より前の値だけを見る
        Assert.Null(_matches.LatestGsp(Rec1, "プリン"));                               // それより前の試合が無い
    }

    [Fact]
    public void LatestGsp_returns_only_value_of_the_same_fighter_and_total_regardless_of_fighter()
    {
        var rec = Recording(@"G:\OBS\rec_c.mp4", Rec1, "rec_c");
        _matches.SaveMatch(rec, Match(1, 60, @"C:\o\c1.mp4",
            new MatchInfo(Gsp: 16000000, GspSource: InfoSource.Auto, MyFighter: "プリン", TotalGsp: 11800000)));
        _matches.SaveMatch(rec, Match(2, 400, @"C:\o\c2.mp4",
            new MatchInfo(Gsp: 9000000, GspSource: InfoSource.Auto, MyFighter: "ピカチュウ", TotalGsp: 11850000)));

        Assert.Equal(16000000, _matches.LatestGsp(Rec2, "プリン"));    // 後にピカチュウの試合があってもプリンの値
        Assert.Equal(9000000, _matches.LatestGsp(Rec2, "ピカチュウ"));
        Assert.Null(_matches.LatestGsp(Rec2, "ネス"));                 // 別キャラの値は返さない
        Assert.Equal(11850000, _matches.LatestTotalGsp(Rec2));         // 総合はキャラによらず直近
        Assert.Null(_matches.LatestTotalGsp(Rec1));
    }

    // ---- お気に入り（TC-16i・TC-11f） ----

    [Fact]
    public void Match_favorite_is_kept_through_resave_and_info_update_and_filters_the_list()
    {
        var ids = SeedVariedMatches();
        _matches.SetFavorite(ids["win1"], true);
        _matches.SetFavorite(ids["lose"], true); // 複数付けられる

        // 同じ試合ファイルで登録し直しても・試合情報を直しても、付けた印は消えない
        var rec = Recording(@"G:\OBS\rec_a.mp4", Rec1, "rec_a");
        _matches.SaveMatch(rec, Match(1, 60, @"C:\o\1.mp4", new MatchInfo(MatchOutcome.Lose, InfoSource.Manual)));
        var lose = _matches.Get(ids["lose"])!;
        _matches.UpdateInfo(lose.Id, lose.ClipPath, lose.Info with { Outcome = MatchOutcome.Win }, DateTime.Now);

        Assert.Equal([ids["lose"], ids["win1"]], _matches.List(new MatchQuery { FavoritesOnly = true }).Select(m => m.Id));
        Assert.True(_matches.Get(ids["win1"])!.Favorite);
        Assert.False(_matches.Get(ids["win2"])!.Favorite);
        Assert.Equal(5, _matches.List(new MatchQuery()).Count);

        _matches.SetFavorite(ids["win1"], false);
        Assert.Equal([ids["lose"]], _matches.List(new MatchQuery { FavoritesOnly = true }).Select(m => m.Id));
    }

    [Fact]
    public void Short_favorite_is_kept_through_readding_the_same_path()
    {
        var ids = SeedVariedMatches();
        var shortId = _shorts.List().Single(s => s.MatchId == ids["win1"]).Id;

        _shorts.SetFavorite(shortId, true);
        _shorts.Add(ids["win1"], @"C:\short\w1.mp4", null, Rec1); // 同じパスで登録し直し

        Assert.True(_shorts.List().Single(s => s.Id == shortId).Favorite);
        _shorts.SetFavorite(shortId, false);
        Assert.False(_shorts.List().Single(s => s.Id == shortId).Favorite);
    }

    [Fact]
    public void Total_gsp_is_saved_and_updated()
    {
        var rec = Recording(@"G:\OBS\rec_c.mp4", Rec1, "rec_c");
        var id = _matches.SaveMatch(rec, Match(1, 60, @"C:\o\c1.mp4",
            new MatchInfo(Gsp: 16000000, GspSource: InfoSource.Auto, MyFighter: "プリン", TotalGsp: 11800000)));
        Assert.Equal(11800000, _matches.Get(id)!.Info.TotalGsp);

        var match = _matches.Get(id)!;
        _matches.UpdateInfo(id, match.ClipPath, match.Info with { TotalGsp = 11900000 }, DateTime.Now);

        Assert.Equal(11900000, _matches.Get(id)!.Info.TotalGsp);
    }

    [Fact]
    public void FindRecording_returns_id_and_file_time_by_path()
    {
        SeedVariedMatches();

        var found = _matches.FindRecording(@"G:\OBS\rec_a.mp4");

        Assert.NotNull(found);
        Assert.Equal(Rec1.AddHours(1), found.FileModifiedAt);
        Assert.Null(_matches.FindRecording(@"G:\OBS\none.mp4"));
    }

    private Dictionary<string, long> SeedVariedMatches()
    {
        var recA = Recording(@"G:\OBS\rec_a.mp4", Rec1, "rec_a");
        var recB = Recording(@"G:\OBS\rec_b.mp4", Rec2, "rec_b");
        var ids = new Dictionary<string, long>
        {
            ["win1"] = _matches.SaveMatch(recA, Match(1, 60, @"C:\o\1.mp4",
                new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 16000000, InfoSource.Auto, "プリン", "カービィ", InfoSource.Auto))),
            ["win2"] = _matches.SaveMatch(recA, Match(2, 400, @"C:\o\2.mp4",
                new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 16100000, InfoSource.Auto, "プリン", "マリオ", InfoSource.Auto))),
            ["lose"] = _matches.SaveMatch(recA, Match(3, 800, @"C:\o\3.mp4",
                new MatchInfo(MatchOutcome.Lose, InfoSource.Auto, 16200000, InfoSource.Auto, "プリン", "クッパ", InfoSource.Auto))),
            ["unknown"] = _matches.SaveMatch(recB, Match(1, 60, @"C:\o\4.mp4",
                new MatchInfo(MatchOutcome.Unknown, InfoSource.Auto, null, null, "プリン", "ゼルダ", InfoSource.Auto), Rec2)),
            ["unjudged"] = _matches.SaveMatch(recB, Match(2, 400, @"C:\o\5.mp4",
                new MatchInfo(MyFighter: "プリン"), Rec2)),
        };
        _shorts.Add(ids["win1"], @"C:\short\w1.mp4", null, Rec1);
        return ids;
    }

    private long[] Ids(MatchQuery query) => [.. _matches.List(query).Select(m => m.Id)];

    private static RecordingEntry Recording(string? path, DateTime recordedAt, string name = "a") =>
        new(path, name, recordedAt, RecordingDateSource.CreationTime, 3600, 1_000_000, recordedAt.AddHours(1));

    // 試合日時＝録画日時（既定 Rec1）＋開始位置。
    private static MatchEntry Match(int no, double? start, string clip, MatchInfo? info = null, DateTime? recordedAt = null)
    {
        var at = recordedAt ?? Rec1;
        return new(no, start, start + 180, 180, start is double s ? at.AddSeconds(s) : at, clip, null, info ?? MatchInfo.Empty);
    }
}
