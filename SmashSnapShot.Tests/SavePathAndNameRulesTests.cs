using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>録画日時・保存先・ファイル名・名前の部分置換の検証（TC-18a〜d, TC-13b, TC-14c）。</summary>
public class SavePathAndNameRulesTests
{
    private static readonly DateTime Start = new(2026, 10, 10, 17, 17, 41);

    // ---- RecordingDateResolver（TC-18a） ----

    [Fact]
    public void Resolve_uses_creation_time_for_original_recording()
    {
        var result = RecordingDateResolver.Resolve(Start, Start.AddHours(3), "anything.mp4");

        Assert.Equal(new RecordingDate(Start, RecordingDateSource.CreationTime), result);
    }

    [Fact]
    public void Resolve_truncates_sub_seconds()
    {
        var result = RecordingDateResolver.Resolve(Start.AddMilliseconds(685), Start.AddHours(1), "x.mp4");

        Assert.Equal(Start, result.Value);
    }

    [Fact]
    public void Resolve_tolerates_creation_slightly_after_write()
    {
        var result = RecordingDateResolver.Resolve(Start.AddSeconds(1), Start, "x.mp4");

        Assert.Equal(RecordingDateSource.CreationTime, result.Source);
    }

    [Fact]
    public void Resolve_copied_file_uses_timestamp_in_name()
    {
        var copiedAt = new DateTime(2026, 10, 20, 9, 0, 0);
        var result = RecordingDateResolver.Resolve(copiedAt, Start.AddHours(3), "2026-10-10 17-17-41.mp4");

        Assert.Equal(new RecordingDate(Start, RecordingDateSource.FileName), result);
    }

    [Fact]
    public void Resolve_copied_file_without_timestamp_uses_last_write_time()
    {
        var copiedAt = new DateTime(2026, 10, 20, 9, 0, 0);
        var written = Start.AddHours(3);
        var result = RecordingDateResolver.Resolve(copiedAt, written, "my recording.mp4");

        Assert.Equal(new RecordingDate(written, RecordingDateSource.LastWriteTime), result);
    }

    [Theory]
    [InlineData(@"G:\OBS\2026-10-10 17-17-41.mp4", true)]
    [InlineData("2026-10-10 17-17-41_052_16358470_W", true)]
    [InlineData("20260823_175955_2026-08-23 16-12-17_match_001", false)]
    [InlineData("2026-13-40 17-17-41.mp4", false)]
    [InlineData("", false)]
    public void TryParseNameTimestamp_reads_leading_obs_timestamp(string name, bool expected)
    {
        Assert.Equal(expected, RecordingDateResolver.TryParseNameTimestamp(name, out var value));
        if (expected)
        {
            Assert.Equal(Start, value);
        }
    }

    [Theory]
    [InlineData(RecordingDateSource.CreationTime, "creation_time")]
    [InlineData(RecordingDateSource.LastWriteTime, "last_write_time")]
    [InlineData(RecordingDateSource.FileName, "file_name")]
    [InlineData(RecordingDateSource.ClipFileTime, "clip_file_time")]
    public void Source_tokens_round_trip(RecordingDateSource source, string token)
    {
        Assert.Equal(token, RecordingDateResolver.ToToken(source));
        Assert.Equal(source, RecordingDateResolver.FromToken(token));
    }

    // ---- SavePathRule（TC-18b, TC-18d） ----

    [Fact]
    public void FolderFor_pads_month_and_day_and_separates_kind()
    {
        var recordedAt = new DateTime(2026, 1, 5, 23, 50, 0);

        Assert.Equal(@"G:\root\カット\2026\01\05", SavePathRule.FolderFor(@"G:\root", SaveKind.Cut, recordedAt));
        Assert.Equal(@"G:\root\ショート\2026\01\05", SavePathRule.FolderFor(@"G:\root", SaveKind.Short, recordedAt));
    }

    [Fact]
    public void CombineInside_keeps_file_under_root()
    {
        var folder = SavePathRule.FolderFor(@"C:\root", SaveKind.Cut, Start);

        Assert.Equal(@"C:\root\カット\2026\10\10\a_001.mp4", SavePathRule.CombineInside(@"C:\root", folder, "a_001.mp4"));
        Assert.Equal(@"C:\root\カット\2026\10\10\b.mp4", SavePathRule.CombineInside(@"C:\root", folder, @"..\..\..\b.mp4"));
        Assert.Equal(@"C:\root\カット\2026\10\10\c.mp4", SavePathRule.CombineInside(@"C:\root", folder, @"D:\elsewhere\c.mp4"));
    }

    [Theory]
    [InlineData(@"C:\root\..\outside")]
    [InlineData(@"C:\rootx\カット")]
    [InlineData(@"D:\root\カット")]
    public void CombineInside_rejects_folder_outside_root(string folder)
    {
        Assert.Throws<ArgumentException>(() => SavePathRule.CombineInside(@"C:\root", folder, "a.mp4"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(@"C:\root\")]
    public void CombineInside_rejects_empty_or_dot_names(string name)
    {
        Assert.Throws<ArgumentException>(() => SavePathRule.CombineInside(@"C:\root", @"C:\root\カット", name));
    }

    // ---- FileNameBuilder（TC-18c） ----

    [Theory]
    [InlineData(16358470L, MatchOutcome.Win, "2026-10-10 17-17-41_052_16358470_W.mp4")]
    [InlineData(16358470L, MatchOutcome.Lose, "2026-10-10 17-17-41_052_16358470_L.mp4")]
    [InlineData(16358470L, MatchOutcome.Unknown, "2026-10-10 17-17-41_052_16358470.mp4")]
    [InlineData(null, MatchOutcome.Win, "2026-10-10 17-17-41_052_W.mp4")]
    [InlineData(null, null, "2026-10-10 17-17-41_052.mp4")]
    public void Build_default_pattern_omits_missing_parts(long? gsp, MatchOutcome? outcome, string expected)
    {
        Assert.Equal(expected, FileNameBuilder.Build(FileNameBuilder.DefaultPattern, "2026-10-10 17-17-41", 52, gsp, outcome));
    }

    [Fact]
    public void Build_follows_custom_order()
    {
        var name = FileNameBuilder.Build("{勝敗}_{録画名}_{番号}", "rec", 3, 8980527, MatchOutcome.Win);

        Assert.Equal("W_rec_003.mp4", name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{録画名}_{世界戦闘力}")]
    [InlineData("{番号}")]
    public void Build_falls_back_to_default_when_pattern_lacks_required_parts(string? pattern)
    {
        Assert.False(FileNameBuilder.IsValidPattern(pattern));
        Assert.Equal("rec_001_W.mp4", FileNameBuilder.Build(pattern, "rec", 1, null, MatchOutcome.Win));
    }

    [Fact]
    public void SanitizeRecordingName_removes_invalid_chars_and_limits_length()
    {
        Assert.Equal("ab", FileNameBuilder.SanitizeRecordingName("a<b>"));
        Assert.Equal("ab", FileNameBuilder.SanitizeRecordingName("a:b"));
        Assert.Equal("abc", FileNameBuilder.SanitizeRecordingName("-..  abc"));
        Assert.Equal("video", FileNameBuilder.SanitizeRecordingName(" .-"));
        Assert.Equal(60, FileNameBuilder.SanitizeRecordingName(new string('x', 80)).Length);
    }

    // ---- NameTokenRules（TC-13b, TC-14c） ----

    [Theory]
    [InlineData(@"C:\c\rec_052.mp4", 16358470L, @"C:\c\rec_052_16358470.mp4")]
    [InlineData(@"C:\c\rec_052_W.mp4", 16358470L, @"C:\c\rec_052_16358470_W.mp4")]
    [InlineData(@"C:\c\rec_052_16000000_L.mp4", 16358470L, @"C:\c\rec_052_16358470_L.mp4")]
    [InlineData(@"C:\c\old_match_003_GSP8980527.mp4", 9012345L, @"C:\c\old_match_003_GSP9012345.mp4")]
    [InlineData(@"C:\c\old_match_003_GSP8980527_W.mp4", 9012345L, @"C:\c\old_match_003_GSP9012345_W.mp4")]
    [InlineData(@"C:\c\rec_052_16358470_W.mp4", null, @"C:\c\rec_052_W.mp4")]
    public void ApplyGsp_replaces_only_the_gsp_part(string path, long? gsp, string expected)
    {
        Assert.Equal(expected, NameTokenRules.ApplyGsp(path, gsp));
    }

    [Theory]
    [InlineData(@"C:\c\rec_052_16358470.mp4", MatchOutcome.Win, @"C:\c\rec_052_16358470_W.mp4")]
    [InlineData(@"C:\c\rec_052_16358470_W.mp4", MatchOutcome.Lose, @"C:\c\rec_052_16358470_L.mp4")]
    [InlineData(@"C:\c\rec_052_16358470_L.mp4", MatchOutcome.Unknown, @"C:\c\rec_052_16358470.mp4")]
    [InlineData(@"C:\c\rec_052_16358470_W.mp4", null, @"C:\c\rec_052_16358470.mp4")]
    public void ApplyOutcome_replaces_only_the_outcome_part(string path, MatchOutcome? outcome, string expected)
    {
        Assert.Equal(expected, NameTokenRules.ApplyOutcome(path, outcome));
    }

    [Fact]
    public void Apply_keeps_gsp_before_outcome_and_round_trips_with_parsers()
    {
        var path = NameTokenRules.Apply(@"C:\c\2026-10-10 17-17-41_052.mp4", 16358470, MatchOutcome.Lose);

        Assert.Equal(@"C:\c\2026-10-10 17-17-41_052_16358470_L.mp4", path);
        Assert.True(GspParsing.TryParseFromFileName(path, out var gsp));
        Assert.Equal(16358470, gsp);
        Assert.True(WinLoseParsing.TryParseFromFileName(path, out var outcome));
        Assert.Equal(MatchOutcome.Lose, outcome);
        Assert.Equal(".mp4", Path.GetExtension(path));
    }
}
