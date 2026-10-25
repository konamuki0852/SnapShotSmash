using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>試合情報の更新でファイル名と DB の整合を保つことの検証（TC-16d）。</summary>
public sealed class MatchInfoUpdaterTests : IDisposable
{
    private static readonly DateTime Rec = new(2026, 10, 10, 17, 17, 41);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly LibraryDb _db = LibraryDb.OpenInMemory();
    private readonly MatchRepository _matches;
    private readonly MatchInfoUpdater _updater;

    public MatchInfoUpdaterTests()
    {
        Directory.CreateDirectory(_dir);
        _matches = new MatchRepository(_db);
        _updater = new MatchInfoUpdater(_matches);
    }

    public void Dispose()
    {
        _db.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Changing_outcome_renames_file_then_updates_db()
    {
        var match = SaveClip("rec_001_16358470_W.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 16358470, InfoSource.Auto));

        var updated = _updater.Update(match, match.Info with { Outcome = MatchOutcome.Lose, OutcomeSource = InfoSource.Manual }, Rec);

        var expected = Path.Combine(_dir, "rec_001_16358470_L.mp4");
        Assert.Equal(expected, updated.ClipPath);
        Assert.True(File.Exists(expected));
        Assert.False(File.Exists(match.ClipPath));
        Assert.Equal((MatchOutcome.Lose, InfoSource.Manual), (updated.Info.Outcome, updated.Info.OutcomeSource));
    }

    [Fact]
    public void Changing_fighters_only_keeps_file_name()
    {
        var match = SaveClip("rec_002_W.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Auto));

        var updated = _updater.Update(match, match.Info with { OpponentFighter = "マリオ", FighterSource = InfoSource.Manual }, Rec);

        Assert.Equal(match.ClipPath, updated.ClipPath);
        Assert.True(File.Exists(match.ClipPath));
        Assert.Equal("マリオ", updated.Info.OpponentFighter);
    }

    [Fact]
    public void Rename_conflict_changes_nothing()
    {
        var match = SaveClip("rec_003_W.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Auto));
        File.WriteAllText(Path.Combine(_dir, "rec_003_L.mp4"), "other");

        var ex = Assert.Throws<MatchFileRenameException>(() =>
            _updater.Update(match, match.Info with { Outcome = MatchOutcome.Lose }, Rec));

        Assert.Equal(Path.Combine(_dir, "rec_003_L.mp4"), ex.To);
        Assert.True(File.Exists(match.ClipPath));
        Assert.Equal("other", File.ReadAllText(Path.Combine(_dir, "rec_003_L.mp4")));
        Assert.Equal(MatchOutcome.Win, _matches.Get(match.Id)!.Info.Outcome);
    }

    [Fact]
    public void Db_failure_renames_file_back()
    {
        var match = SaveClip("rec_004_W.mp4", new MatchInfo(MatchOutcome.Win, InfoSource.Auto));
        _matches.Remove([match.Id]); // DB の更新を失敗させる（行が無い）

        Assert.Throws<InvalidOperationException>(() =>
            _updater.Update(match, match.Info with { Outcome = MatchOutcome.Lose }, Rec));

        Assert.True(File.Exists(match.ClipPath));
        Assert.False(File.Exists(Path.Combine(_dir, "rec_004_L.mp4")));
    }

    private MatchRecord SaveClip(string fileName, MatchInfo info)
    {
        var path = Path.Combine(_dir, fileName);
        File.WriteAllText(path, "clip");
        var no = int.Parse(fileName.Split('_')[1], System.Globalization.CultureInfo.InvariantCulture);
        var id = _matches.SaveMatch(
            new RecordingEntry(@"G:\OBS\rec.mp4", "rec", Rec, RecordingDateSource.CreationTime),
            new MatchEntry(no, 10 * no, (10 * no) + 5, 5, Rec.AddSeconds(10 * no), path, null, info));
        return _matches.Get(id)!;
    }
}
