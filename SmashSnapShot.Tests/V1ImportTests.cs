using System.IO;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>v1.x の名前の解析・取り込み・再構築の検証（TC-20a, TC-20b）。</summary>
public sealed class V1ImportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 26, 12, 0, 0);
    private static readonly DateTime Written = new(2026, 10, 11, 13, 44, 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));

    public V1ImportTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    // ---- 名前の解析（TC-20a） ----

    [Theory]
    [InlineData(@"G:\x\2026-10-10 17-17-41_052_16358470_W.mp4", "2026-10-10 17-17-41", 52, 16358470L, MatchOutcome.Win)]
    [InlineData("2026-10-09 19-25-04_001_13574587.mp4", "2026-10-09 19-25-04", 1, 13574587L, null)]
    [InlineData("2026-08-23 16-12-17_003.mp4", "2026-08-23 16-12-17", 3, null, null)]
    [InlineData("2026-08-23 16-12-17_003_L.mp4", "2026-08-23 16-12-17", 3, null, MatchOutcome.Lose)]
    [InlineData("rec_012_GSP8980527.mp4", "rec", 12, 8980527L, null)]
    [InlineData("rec_012_GSP8980527_w.mp4", "rec", 12, 8980527L, MatchOutcome.Win)]
    [InlineData("20260823_175955_2026-08-23 16-12-17_match_001.mp4", "2026-08-23 16-12-17", 1, null, null)]
    [InlineData("20260823_175955_2026-08-23 16-12-17_match_001_GSP16110094.mp4", "2026-08-23 16-12-17", 1, 16110094L, null)]
    [InlineData("my clip.mp4", "my clip", null, null, null)]
    [InlineData("rec_1000.mp4", "rec", 1000, null, null)]
    [InlineData("rec_000.mp4", "rec", null, null, null)]
    [InlineData("rec_052_123456.mp4", "rec_052_123456", null, null, null)] // 6 桁は世界戦闘力として受け付けない
    public void Parse_extracts_parts_from_the_end(string name, string recording, int? no, long? gsp, MatchOutcome? outcome)
    {
        Assert.Equal(new V1NameParts(recording, no, gsp, outcome), V1NameParser.Parse(name));
    }

    // ---- 取り込み（TC-20b） ----

    [Fact]
    public void Import_builds_recordings_matches_and_shorts_from_v1_entries()
    {
        using var db = LibraryDb.OpenInMemory();
        var files = V1Files();
        var importer = new V1Importer(db);

        var summary = importer.Import(V1Entries(), p => files.TryGetValue(p, out var t) ? t : null, ThumbFor, Now);

        Assert.Equal(new V1ImportSummary(Matches: 5, Shorts: 1, Missing: 2, Skipped: 0, DateFallbacks: 2), summary);
        Assert.True(importer.IsCompleted);

        var matches = new MatchRepository(db).List(new MatchQuery { Sort = MatchSort.OldestFirst });
        var m51 = matches.Single(m => m.ClipPath.EndsWith("_051_16358470.mp4", StringComparison.Ordinal));
        Assert.Equal(new MatchInfo(MatchOutcome.Lose, InfoSource.FileName, 16358470, InfoSource.FileName), m51.Info);
        Assert.Equal((new DateTime(2026, 10, 10, 17, 17, 41), 51), (m51.RecordedAt, m51.MatchNo));
        Assert.Equal(m51.RecordedAt, m51.PlayedAt);
        Assert.Equal(ThumbFor(m51.ClipPath), m51.ThumbPath);

        var m52 = matches.Single(m => m.MatchNo == 52);
        Assert.True(m52.Shorted);
        Assert.Equal(MatchOutcome.Win, m52.Info.Outcome);
        Assert.Equal(m51.RecordingId, m52.RecordingId);

        var old = matches.Single(m => m.ClipPath.Contains("match_001", StringComparison.Ordinal));
        Assert.Equal(("2026-08-23 16-12-17", 8980527L), (old.RecordingName, old.Info.Gsp));

        var noTimestamp = matches.Where(m => m.RecordingName == "my clip").OrderBy(m => m.MatchNo).ToList();
        Assert.Equal([7, 8], noTimestamp.Select(m => m.MatchNo));
        Assert.All(noTimestamp, m => Assert.Equal(Written, m.RecordedAt));

        var shortRecord = Assert.Single(new ShortRepository(db).List());
        Assert.Equal((true, (long?)null), (shortRecord.Uploaded, shortRecord.MatchId));
    }

    [Fact]
    public void Import_twice_skips_existing_rows()
    {
        using var db = LibraryDb.OpenInMemory();
        var files = V1Files();
        var importer = new V1Importer(db);
        importer.Import(V1Entries(), p => files.TryGetValue(p, out var t) ? t : null, ThumbFor, Now);

        var again = importer.Import(V1Entries(), p => files.TryGetValue(p, out var t) ? t : null, ThumbFor, Now);

        Assert.Equal(new V1ImportSummary(0, 0, 2, 6, 0), again);
        Assert.Equal(5, new MatchRepository(db).List(new MatchQuery()).Count);
    }

    [Fact]
    public void Rebuild_backs_up_clears_and_adds_files_found_under_save_root()
    {
        var path = Path.Combine(_dir, "library.db");
        var backup = Path.Combine(_dir, "library.db.bak-rebuild");
        var files = V1Files();
        files[@"G:\root\カット\2026\10\25\2026-10-25 10-00-00_001_15000000_L.mp4"] = Written;
        files[@"G:\root\ショート\2026\10\25\s2.mp4"] = Written;

        using var db = LibraryDb.OpenFile(path);
        var matches = new MatchRepository(db);
        var importer = new V1Importer(db);
        importer.Import(V1Entries(), p => files.TryGetValue(p, out var t) ? t : null, ThumbFor, Now);
        var target = matches.List(new MatchQuery()).Single(m => m.MatchNo == 52);
        matches.UpdateInfo(target.Id, target.ClipPath, target.Info with { MyFighter = "プリン", FighterSource = InfoSource.Manual }, Now);

        var summary = importer.Rebuild(V1Entries(),
            [@"G:\root\カット\2026\10\25\2026-10-25 10-00-00_001_15000000_L.mp4", @"G:\v1\10\10\2026-10-10 17-17-41_051_16358470.mp4"],
            [@"G:\root\ショート\2026\10\25\s2.mp4"],
            p => files.TryGetValue(p, out var t) ? t : null, ThumbFor, Now, backup);

        Assert.Equal(new V1ImportSummary(6, 2, 2, 0, 2), summary);
        Assert.True(File.Exists(backup));
        var rebuilt = matches.List(new MatchQuery());
        Assert.Null(rebuilt.Single(m => m.MatchNo == 52 && m.RecordingName == "2026-10-10 17-17-41").Info.MyFighter);
        Assert.Contains(rebuilt, m => m.RecordingName == "2026-10-25 10-00-00" && m.Info.Outcome == MatchOutcome.Lose);
        Assert.True(importer.IsCompleted);
    }

    private static IEnumerable<ManagedFileEntry> V1Entries() =>
    [
        new() { Path = @"G:\v1\10\10\2026-10-10 17-17-41_051_16358470.mp4", Kind = ManagedFileKinds.Cut, WinLose = "lose" },
        new() { Path = @"G:\v1\10\10\2026-10-10 17-17-41_052_16358470_W.mp4", Kind = ManagedFileKinds.Cut, Gsp = 16358470, WinLose = "win", Shorted = true },
        new() { Path = @"G:\v1\10\10\2026-10-10 17-17-41_053.mp4", Kind = ManagedFileKinds.Cut },
        new() { Path = @"G:\v1\8_23\20260823_175955_2026-08-23 16-12-17_match_001_GSP8980527.mp4", Kind = ManagedFileKinds.Cut },
        new() { Path = @"G:\v1\misc\my clip.mp4", Kind = ManagedFileKinds.Cut },
        new() { Path = @"G:\v1\misc\my clip_007.mp4", Kind = ManagedFileKinds.Cut },
        new() { Path = @"G:\v1\short\s.mp4", Kind = ManagedFileKinds.Short, Uploaded = true },
        new() { Path = @"G:\v1\short\gone.mp4", Kind = ManagedFileKinds.Short },
        new() { Path = @"G:\v1\10\10\2026-10-10 17-17-41_051_16358470.mp4", Kind = ManagedFileKinds.Cut }, // 重複登録
    ];

    private static Dictionary<string, DateTime> V1Files() => new(StringComparer.OrdinalIgnoreCase)
    {
        [@"G:\v1\10\10\2026-10-10 17-17-41_051_16358470.mp4"] = Written,
        [@"G:\v1\10\10\2026-10-10 17-17-41_052_16358470_W.mp4"] = Written,
        [@"G:\v1\8_23\20260823_175955_2026-08-23 16-12-17_match_001_GSP8980527.mp4"] = Written,
        [@"G:\v1\misc\my clip.mp4"] = Written.AddMinutes(5),
        [@"G:\v1\misc\my clip_007.mp4"] = Written,
        [@"G:\v1\short\s.mp4"] = Written,
    };

    private static string ThumbFor(string path) => @"C:\thumbs\" + Path.GetFileNameWithoutExtension(path) + ".jpg";
}
