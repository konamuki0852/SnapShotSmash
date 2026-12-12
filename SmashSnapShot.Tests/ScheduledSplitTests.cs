using System.IO;
using System.Xml.Linq;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// 録画の自動分割（REQ-26・FN-31）の検証: 対象の選定・録画ごとの分割・失敗と見送り・前提・検出の値・時刻とタスク XML・
/// 結果ファイル・分割の記録（TC-26a〜g・i・j）。解析と保存は差し替え、FFmpeg と本物の予約は使わない。
/// </summary>
public sealed class ScheduledSplitTests : IDisposable
{
    private static readonly DateTime Rec = new(2026, 10, 11, 20, 37, 45);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly string _source;
    private readonly string _saveRoot;
    private readonly LibraryDb _db;
    private readonly MatchRepository _matches;
    private readonly AppSettings _settings;
    private readonly List<(string Recording, IReadOnlyList<SaveItem> Items)> _saved = [];
    private readonly List<string> _cleaned = [];
    private readonly List<ScheduleStatus> _written = [];

    public ScheduledSplitTests()
    {
        _source = Path.Combine(_dir, "rec");
        _saveRoot = Path.Combine(_dir, "root");
        Directory.CreateDirectory(_source);
        Directory.CreateDirectory(_saveRoot);
        _db = LibraryDb.OpenFile(Path.Combine(_dir, "library.db"));
        _matches = new MatchRepository(_db);
        _settings = new AppSettings
        {
            SaveRoot = _saveRoot,
            DetectionProfileToken = "standard",
            Schedule = new ScheduleSettings { Enabled = true, SourceFolder = _source },
        };
    }

    public void Dispose()
    {
        _db.Dispose();
        LibraryDb.ReleaseFile(Path.Combine(_dir, "library.db"));
        TestFolders.Delete(_dir);
    }

    // ---- TC-26a 対象の選定 ----

    [Fact]
    public void Select_takes_top_level_allowed_unsplit_recordings_oldest_first()
    {
        var cut = Path.Combine(_saveRoot, SavePathRule.CutFolderName, "2026", "10", "11", "old_001.mp4");
        var files = new[]
        {
            Path.Combine(_source, "b.mkv"),
            Path.Combine(_source, "a.mp4"),
            Path.Combine(_source, "notes.txt"),
            Path.Combine(_source, "split.mp4"),
            Path.Combine(_source, "rewritten.mp4"),
            cut,
        };
        var modified = new DateTime(2026, 10, 11, 21, 0, 0);
        var records = new[]
        {
            new SplitRecord(Path.Combine(_source, "SPLIT.MP4"), modified.AddMilliseconds(-400)), // 大文字小文字の違い・1 秒未満の差
            new SplitRecord(Path.Combine(_source, "rewritten.mp4"), modified.AddSeconds(-2)),    // 書き換えた録画
        };
        var recordedAt = new Dictionary<string, DateTime>
        {
            [files[0]] = Rec.AddHours(1),
            [files[1]] = Rec,
            [files[4]] = Rec.AddHours(2),
        };

        var targets = ScheduledSplitTargets.Select(files, _saveRoot, records, _ => modified, f => recordedAt.GetValueOrDefault(f, Rec));

        Assert.Equal([files[1], files[0], files[4]], targets);
    }

    [Fact]
    public void Folder_inside_cut_or_short_is_refused()
    {
        Assert.True(ScheduledSplitTargets.IsInsideOutputs(Path.Combine(_saveRoot, SavePathRule.CutFolderName), _saveRoot));
        Assert.True(ScheduledSplitTargets.IsInsideOutputs(Path.Combine(_saveRoot, SavePathRule.ShortFolderName, "2026"), _saveRoot));
        Assert.False(ScheduledSplitTargets.IsInsideOutputs(_source, _saveRoot));
        Assert.False(ScheduledSplitTargets.IsInsideOutputs(_source, null));
    }

    [Fact]
    public async Task Runner_ignores_subfolders_and_already_split_recordings()
    {
        var done = CreateRecording("done.mp4");
        _matches.MarkSplit(done, File.GetLastWriteTime(done), SplitSource.Manual, 2, DateTime.Now);
        Directory.CreateDirectory(Path.Combine(_source, "sub"));
        File.WriteAllText(Path.Combine(_source, "sub", "deep.mp4"), "");
        var fresh = CreateRecording("fresh.mp4");

        var status = await CreateRunner(_ => [Match(1)]).RunAsync();

        Assert.Null(status.Problem);
        Assert.Equal(["fresh.mp4"], status.Items.Select(i => i.FileName));
        Assert.Equal([fresh], _saved.Select(s => s.Recording));
    }

    // ---- TC-26b 録画ごとの分割 ----

    [Fact]
    public async Task Runner_saves_only_matches_and_records_the_split()
    {
        var path = CreateRecording("rec.mp4");

        var status = await CreateRunner(_ =>
        [
            NonMatch(0, 0), Match(1, 1), NonMatch(2, 2), Match(3, 2), Match(4, 3),
        ]).RunAsync();

        var (_, items) = Assert.Single(_saved);
        Assert.Equal([1, 2, 3], items.Select(i => i.Segment.MatchNo));
        var folder = SavePathRule.FolderFor(_saveRoot, SaveKind.Cut, Rec);
        Assert.All(items, i => Assert.Equal(folder, Path.GetDirectoryName(i.TargetPath)));
        Assert.Equal("rec_001.mp4", Path.GetFileName(items[0].TargetPath));
        var item = Assert.Single(status.Items);
        Assert.Equal(new ScheduleStatusItem("rec.mp4", ScheduleStatusItem.Split, 3, 0), item);
        Assert.Equal([path], _cleaned);
        Assert.Equal(path, Assert.Single(_matches.SplitRecords()).Path);
        Assert.Equal("scheduled|3", QueryOne("SELECT source || '|' || matches FROM split_log;"));
        Assert.NotNull(status.FinishedAt);
        Assert.True(_written.Count >= 3); // 始め・録画ごと・終わり
    }

    // ---- TC-26c 同名はスキップ・0 試合でも記録 ----

    [Fact]
    public async Task Runner_skips_existing_names_and_records_recordings_without_matches()
    {
        CreateRecording("a.mp4", Rec);
        CreateRecording("b.mp4", Rec.AddHours(1));
        var folder = SavePathRule.FolderFor(_saveRoot, SaveKind.Cut, Rec);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a_001.mp4"), "前回保存した試合");

        var status = await CreateRunner(path => Path.GetFileName(path) == "a.mp4" ? [Match(1), Match(2, 2)] : [NonMatch(0, 0)]).RunAsync();

        var (_, items) = Assert.Single(_saved);
        Assert.Equal(["a_002.mp4"], items.Select(i => Path.GetFileName(i.TargetPath)));
        Assert.Equal(new ScheduleStatusItem("a.mp4", ScheduleStatusItem.Split, 1, 1), status.Items[0]);
        Assert.Equal(new ScheduleStatusItem("b.mp4", ScheduleStatusItem.Split, 0, 0), status.Items[1]);
        Assert.Equal(2, _matches.SplitRecords().Count);

        // 次の回はどちらも対象にならない
        _saved.Clear();
        var again = await CreateRunner(_ => [Match(1)]).RunAsync();
        Assert.Empty(again.Items);
        Assert.Empty(_saved);
    }

    // ---- TC-26d 失敗・見送り・致命的 ----

    [Fact]
    public async Task Runner_continues_after_failures_and_does_not_record_them()
    {
        CreateRecording("1_broken.mp4", Rec);
        var busy = CreateRecording("2_busy.mp4", Rec.AddHours(1));
        CreateRecording("3_ok.mp4", Rec.AddHours(2));
        CreateRecording("4_partial.mp4", Rec.AddHours(3));
        var runner = CreateRunner(path => Path.GetFileName(path) == "1_broken.mp4"
            ? throw new InvalidDataException("moov atom not found")
            : [Match(1), Match(2, 2)]);
        runner.Save = (analysis, items) =>
        {
            _saved.Add((analysis.Recording.Path!, items));
            return Task.FromResult(analysis.Recording.Name == "4_partial"
                ? new SaveOutcome([1], [new SaveFailure(2, items[1].TargetPath, "書き出しに失敗")])
                : new SaveOutcome([.. items.Select((_, i) => (long)i + 1)], []));
        };
        using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) // 録画ソフトが書いている途中
        {
            var status = await runner.RunAsync();

            Assert.Null(status.Problem);
            Assert.Equal(
                [ScheduleStatusItem.Failed, ScheduleStatusItem.InUse, ScheduleStatusItem.Split, ScheduleStatusItem.Failed],
                status.Items.Select(i => i.Result));
            Assert.NotNull(status.Items[0].Message);
            Assert.Equal(1, status.Items[3].Matches);
        }

        Assert.Equal(["3_ok.mp4"], _matches.SplitRecords().Select(r => Path.GetFileName(r.Path)));
        Assert.Equal(2, _cleaned.Count(c => Path.GetFileName(c) is "3_ok.mp4" or "4_partial.mp4"));
    }

    [Fact]
    public async Task Runner_stops_on_fatal_save_error()
    {
        CreateRecording("a.mp4", Rec);
        CreateRecording("b.mp4", Rec.AddHours(1));
        var runner = CreateRunner(_ => [Match(1)]);
        runner.Save = (_, _) => throw new SaveRootUnavailableException(_saveRoot, "外付けドライブが外れた");

        var status = await runner.RunAsync();

        Assert.NotNull(status.Problem);
        Assert.Equal(["a.mp4"], status.Items.Select(i => i.FileName));
        Assert.Empty(_matches.SplitRecords());
    }

    [Fact]
    public async Task Runner_stops_when_free_space_is_short()
    {
        CreateRecording("a.mp4", Rec);
        CreateRecording("b.mp4", Rec.AddHours(1));
        var runner = CreateRunner(_ => [Match(1)]);
        runner.FreeSpace = _ => 1;

        var status = await runner.RunAsync();

        Assert.Contains("空き", status.Problem);
        Assert.Single(status.Items);
        Assert.Empty(_saved);
    }

    // ---- TC-26e 前提の不足 ----

    [Theory]
    [InlineData("off", "オフ")]
    [InlineData("no-folder", "録画のフォルダ")]
    [InlineData("no-root", "保存ルート")]
    [InlineData("no-ffmpeg", "FFmpeg")]
    [InlineData("no-db", "試合データ")]
    public async Task Runner_does_nothing_when_preconditions_fail(string condition, string expected)
    {
        CreateRecording("a.mp4");
        switch (condition)
        {
            case "off": _settings.Schedule.Enabled = false; break;
            case "no-folder": _settings.Schedule.SourceFolder = Path.Combine(_dir, "missing"); break;
            case "no-root": _settings.SaveRoot = null; break;
        }

        var runner = CreateRunner(_ => [Match(1)], withDb: condition != "no-db");
        if (condition == "no-ffmpeg")
        {
            runner.FFmpegAvailable = () => Task.FromResult(false);
        }

        var status = await runner.RunAsync();

        Assert.Contains(expected, status.Problem);
        Assert.Empty(status.Items);
        Assert.NotNull(status.FinishedAt);
        Assert.Empty(_saved);
    }

    // ---- TC-26f 自動分割の検出の値 ----

    [Fact]
    public void Schedule_detection_follows_manual_by_default_and_own_values_otherwise()
    {
        var settings = new AppSettings { DetectionProfileToken = "custom", SilenceThresholdDb = -60, BattleMinSeconds = 25 };
        Assert.True(settings.Schedule.UseManualDetection);
        Assert.Equal(settings.EffectiveDetection, settings.ScheduleDetection);

        settings.Schedule.UseManualDetection = false;
        settings.Schedule.Profile = DetectionProfile.BlackOnly;
        Assert.False(settings.ScheduleDetection.SilenceEnabled);
        Assert.Equal(DetectionProfiles.StandardBattleMinSeconds, settings.ScheduleDetection.BattleMinSeconds);

        settings.Schedule.Profile = DetectionProfile.Custom;
        settings.Schedule.SilenceThresholdDb = -50;
        Assert.Equal(-50, settings.ScheduleDetection.SilenceThresholdDb);
        Assert.Equal(-60, settings.EffectiveDetection.SilenceThresholdDb); // 手動は変わらない

        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal(settings.ScheduleDetection, loaded.ScheduleDetection);
        Assert.Equal(settings.EffectiveDetection, loaded.EffectiveDetection);
    }

    [Fact]
    public void Old_settings_without_schedule_get_defaults()
    {
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"DetectionProfile":"standard"}""")!;

        Assert.False(loaded.Schedule.Enabled);
        Assert.Equal("03:00", loaded.Schedule.Time);
        Assert.True(loaded.Schedule.UseManualDetection);
    }

    [Fact]
    public async Task Runner_analyzes_with_schedule_detection()
    {
        CreateRecording("a.mp4");
        _settings.Schedule.UseManualDetection = false;
        _settings.Schedule.Profile = DetectionProfile.SilenceOnly;
        DetectionParameters? used = null;
        var runner = CreateRunner(_ => [Match(1)]);
        var analyze = runner.Analyze;
        runner.Analyze = (path, detection) =>
        {
            used = detection;
            return analyze(path, detection);
        };

        await runner.RunAsync();

        Assert.Equal(_settings.Schedule.OwnDetection, used);
        Assert.False(used!.BlackEnabled);
    }

    // ---- TC-26g 時刻とタスク XML ----

    [Theory]
    [InlineData("03:00", 3, 0)]
    [InlineData("7:5", 7, 5)]
    [InlineData("23:59", 23, 59)]
    [InlineData("24:00", 3, 0)]
    [InlineData("12:60", 3, 0)]
    [InlineData("abc", 3, 0)]
    [InlineData("", 3, 0)]
    [InlineData(null, 3, 0)]
    public void ParseTime_reads_valid_times_and_falls_back_to_three(string? text, int hour, int minute)
    {
        Assert.Equal(new TimeOnly(hour, minute), ScheduleSettings.ParseTime(text));
    }

    [Fact]
    public void Task_xml_runs_daily_as_the_signed_in_user_with_the_argument()
    {
        var exe = @"C:\Apps\Smash & Snap\SmashSnapShot.exe";

        var xml = ScheduledTaskXml.Build(exe, new TimeOnly(4, 30), new DateOnly(2026, 12, 6), @"PC\user");

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>", xml);
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string Value(string name) => doc.Descendants(ns + name).Single().Value;
        Assert.Equal("2026-12-06T04:30:00", Value("StartBoundary"));
        Assert.Equal("1", Value("DaysInterval"));
        Assert.Equal(@"PC\user", Value("UserId"));
        Assert.Equal("InteractiveToken", Value("LogonType"));
        Assert.Equal("LeastPrivilege", Value("RunLevel"));
        Assert.Equal("true", Value("StartWhenAvailable"));
        Assert.Equal("IgnoreNew", Value("MultipleInstancesPolicy"));
        Assert.Equal("false", Value("DisallowStartIfOnBatteries"));
        Assert.Equal("false", Value("StopIfGoingOnBatteries"));
        Assert.Equal("false", Value("WakeToRun"));
        Assert.Equal("PT23H", Value("ExecutionTimeLimit"));
        Assert.Equal(exe, Value("Command"));
        Assert.Equal("--scheduled-split", Value("Arguments"));
        Assert.Equal(@"C:\Apps\Smash & Snap", Value("WorkingDirectory"));
        Assert.Contains("&amp;", xml);
    }

    [Fact]
    public void Scheduled_mode_is_requested_by_the_argument()
    {
        Assert.True(ScheduledSplitMode.IsRequested(["--Scheduled-Split"]));
        Assert.False(ScheduledSplitMode.IsRequested([]));
        Assert.False(ScheduledSplitMode.IsRequested(["--other"]));
    }

    // ---- TC-26i 結果ファイル ----

    [Fact]
    public void Status_file_round_trips_and_ignores_broken_json()
    {
        var path = Path.Combine(_dir, "schedule-status.json");
        var status = new ScheduleStatus
        {
            StartedAt = new DateTime(2026, 12, 6, 3, 0, 0),
            FinishedAt = new DateTime(2026, 12, 6, 3, 40, 0),
            Items = [new("a.mp4", ScheduleStatusItem.Split, 5, 1), new("b.mp4", ScheduleStatusItem.Failed, 0, 0, "読めません")],
        };

        ScheduleStatusFile.Write(path, status);
        var loaded = ScheduleStatusFile.Read(path)!;

        Assert.Equal(status.StartedAt, loaded.StartedAt);
        Assert.Equal(status.FinishedAt, loaded.FinishedAt);
        Assert.Equal(status.Items, loaded.Items);

        File.WriteAllText(path, "{ 壊れた");
        Assert.Null(ScheduleStatusFile.Read(path));
        Assert.Null(ScheduleStatusFile.Read(Path.Combine(_dir, "missing.json")));
    }

    [Fact]
    public void Status_text_describes_each_state()
    {
        var started = new DateTime(2026, 12, 6, 3, 0, 0);
        Assert.Equal("まだ分割していません。", ScheduleStatusFile.Describe(null, running: false));

        var unfinished = new ScheduleStatus { StartedAt = started };
        Assert.Contains("途中で終わりました", ScheduleStatusFile.Describe(unfinished, running: false));
        Assert.StartsWith("分割しています", ScheduleStatusFile.Describe(unfinished, running: true));

        var empty = new ScheduleStatus { StartedAt = started, FinishedAt = started };
        Assert.Contains("分割する録画はありませんでした", ScheduleStatusFile.Describe(empty, running: false));

        var done = new ScheduleStatus
        {
            StartedAt = started,
            FinishedAt = started.AddMinutes(30),
            Items = [new("a.mp4", ScheduleStatusItem.Split, 5, 1), new("b.mp4", ScheduleStatusItem.InUse), new("c.mp4", ScheduleStatusItem.Failed, 0, 0, "読めません")],
        };
        var text = ScheduleStatusFile.Describe(done, running: false);
        Assert.Contains("12/6 3:30", text);
        Assert.Contains("録画 1 本を分割し 5 試合を保存", text);
        Assert.Contains("保存済みの 1 試合は飛ばしました", text);
        Assert.Contains("録画中の 1 本は次回に回しました", text);
        Assert.Contains("・c.mp4: 読めません", text);

        var problem = new ScheduleStatus { StartedAt = started, FinishedAt = started, Problem = "録画のフォルダが見つかりません。" };
        Assert.Contains("分割できませんでした。録画のフォルダが見つかりません。", ScheduleStatusFile.Describe(problem, running: false));
    }

    // ---- TC-26j 分割の記録 ----

    [Fact]
    public void Mark_split_overwrites_the_same_path_ignoring_case()
    {
        var path = Path.Combine(_source, "a.mp4");
        _matches.MarkSplit(path, Rec, SplitSource.Manual, 3, DateTime.Now);
        _matches.MarkSplit(path.ToUpperInvariant(), Rec.AddHours(1), SplitSource.Scheduled, 0, DateTime.Now);

        var record = Assert.Single(_matches.SplitRecords());
        Assert.Equal(Rec.AddHours(1), record.FileModifiedAt);
        Assert.Equal("scheduled|0", QueryOne("SELECT source || '|' || matches FROM split_log;"));
    }

    [Fact]
    public void Split_log_survives_removing_matches()
    {
        var path = Path.Combine(_source, "a.mp4");
        var id = _matches.SaveMatch(new RecordingEntry(path, "a", Rec, RecordingDateSource.CreationTime, FileModifiedAt: Rec),
            new MatchEntry(1, 0, 60, 60, Rec, Path.Combine(_saveRoot, "a_001.mp4"), null, MatchInfo.Empty));
        _matches.MarkSplit(path, Rec, SplitSource.Manual, 1, DateTime.Now);

        _matches.Remove([id]);

        Assert.Equal("0", QueryOne("SELECT COUNT(*) FROM recordings;"));
        Assert.Single(_matches.SplitRecords());
    }

    // ---- 補助 ----

    private ScheduledSplitRunner CreateRunner(Func<string, IReadOnlyList<AnalyzedSegment>> segments, bool withDb = true)
    {
        var runner = new ScheduledSplitRunner(_settings, withDb ? _matches : null)
        {
            Analyze = (path, detection) => Task.FromResult(new AnalysisResult(
                new RecordingEntry(path, Path.GetFileNameWithoutExtension(path), Rec, RecordingDateSource.CreationTime, 600, 2048,
                    File.GetLastWriteTime(path)),
                segments(path), detection, new CleanupProbe(() => _cleaned.Add(path)))),
            Save = (analysis, items) =>
            {
                _saved.Add((analysis.Recording.Path!, items));
                return Task.FromResult(new SaveOutcome([.. items.Select((_, i) => (long)i + 1)], []));
            },
            CanWriteSaveRoot = Directory.Exists,
            FFmpegAvailable = () => Task.FromResult(true),
            FreeSpace = _ => null,
            WriteStatus = status => _written.Add(status),
        };
        return runner;
    }

    private string CreateRecording(string name, DateTime? recordedAt = null)
    {
        var path = Path.Combine(_source, name);
        File.WriteAllText(path, "");
        var at = recordedAt ?? Rec;
        File.SetCreationTime(path, at);
        File.SetLastWriteTime(path, at.AddMinutes(30));
        return path;
    }

    private static AnalyzedSegment Match(int index, int? no = null) =>
        new(index, index * 100, index * 100 + 60, true, no ?? index, "", MatchInfo.Empty);

    private static AnalyzedSegment NonMatch(int index, int _) => new(index, index * 100, index * 100 + 10, false, null, "", MatchInfo.Empty);

    private string QueryOne(string sql)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    /// <summary>後片付けが呼ばれたことを記録する作業フォルダの持ち主。</summary>
    private sealed class CleanupProbe(Action cleaned) : VideoProcessingService
    {
        public override void CleanupWorkDir() => cleaned();
    }
}
