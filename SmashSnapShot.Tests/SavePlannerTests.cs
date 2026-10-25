using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>保存の計画（出力先・同名の方針・容量の見積もり）の検証（TC-18c, TC-18e の自動化できる部分, PRC-05/06）。</summary>
public class SavePlannerTests
{
    private const string Root = @"C:\root";
    private static readonly DateTime RecordedAt = new(2026, 10, 10, 17, 17, 41);

    private static readonly AnalysisResult Analysis = new(
        new RecordingEntry(@"G:\OBS\2026-10-10 17-17-41.mp4", "2026-10-10 17-17-41", RecordedAt, RecordingDateSource.CreationTime,
            DurationSec: 1000, SizeBytes: 1_000_000_000),
        [
            Segment(0, 0, 20, false, null),
            Segment(1, 20, 220, true, 1),
            Segment(2, 220, 240, false, null),
            Segment(3, 240, 440, true, 2),
        ],
        DetectionProfiles.Defaults,
        new VideoProcessingService());

    [Fact]
    public void Create_puts_files_in_recording_date_folder_with_pattern_names()
    {
        var plan = SavePlanner.Create(Analysis, Selected(), Root, FileNameBuilder.DefaultPattern, null, _ => false);

        Assert.Equal(@"C:\root\カット\2026\10\10", plan.Folder);
        Assert.Equal(
            [@"C:\root\カット\2026\10\10\2026-10-10 17-17-41_001_16358470_W.mp4", @"C:\root\カット\2026\10\10\2026-10-10 17-17-41_002_L.mp4"],
            plan.Items.Select(i => i.TargetPath));
        Assert.Empty(plan.Conflicts);
        Assert.Equal((long)(2 * 200_000_000 * SavePlanner.SizeMargin), plan.RequiredBytes);
    }

    [Fact]
    public void Create_with_folder_override_uses_chosen_folder()
    {
        var plan = SavePlanner.Create(Analysis, Selected(), Root, null, @"D:\elsewhere", _ => false);

        Assert.Equal(@"D:\elsewhere", plan.Folder);
        Assert.All(plan.Items, i => Assert.StartsWith(@"D:\elsewhere\", i.TargetPath, StringComparison.Ordinal));
    }

    [Fact]
    public void Conflicts_are_reported_and_policies_apply()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\root\カット\2026\10\10\2026-10-10 17-17-41_001_16358470_W.mp4",
            @"C:\root\カット\2026\10\10\2026-10-10 17-17-41 (2)_001_16358470_W.mp4",
        };
        var plan = SavePlanner.Create(Analysis, Selected(), Root, null, null, existing.Contains);
        Assert.Equal([@"C:\root\カット\2026\10\10\2026-10-10 17-17-41_001_16358470_W.mp4"], plan.Conflicts);

        var overwrite = SavePlanner.ApplyPolicy(plan, ConflictPolicy.Overwrite, Analysis, null, existing.Contains);
        Assert.Equal(plan.Items, overwrite.Items);
        Assert.Empty(overwrite.Conflicts);

        var skip = SavePlanner.ApplyPolicy(plan, ConflictPolicy.Skip, Analysis, null, existing.Contains);
        Assert.Equal([2], skip.Items.Select(i => i.Segment.MatchNo!.Value));

        var rename = SavePlanner.ApplyPolicy(plan, ConflictPolicy.Rename, Analysis, null, existing.Contains);
        Assert.Equal(@"C:\root\カット\2026\10\10\2026-10-10 17-17-41 (3)_001_16358470_W.mp4", rename.Items[0].TargetPath);
        Assert.Equal(plan.Items[1], rename.Items[1]);
        Assert.EndsWith("_16358470_L.mp4", NameTokenRules.ApplyOutcome(rename.Items[0].TargetPath, MatchOutcome.Lose), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 1000.0)]
    [InlineData(1_000_000L, null)]
    [InlineData(1_000_000L, 0.0)]
    public void EstimateBytes_is_zero_when_unknown(long? size, double? duration)
    {
        Assert.Equal(0, SavePlanner.EstimateBytes(size, duration, [100]));
    }

    private static List<(AnalyzedSegment, MatchInfo)> Selected() =>
    [
        (Analysis.Segments[1], new MatchInfo(MatchOutcome.Win, InfoSource.Auto, 16358470, InfoSource.Auto)),
        (Analysis.Segments[3], new MatchInfo(MatchOutcome.Lose, InfoSource.Manual)),
    ];

    private static AnalyzedSegment Segment(int index, double start, double end, bool isMatch, int? no) =>
        new(index, start, end, isMatch, no, "", MatchInfo.Empty);
}
