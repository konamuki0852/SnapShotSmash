using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using Xunit.Abstractions;

namespace SmashSnapShot.Tests;

/// <summary>解析ジョブを実際の録画で動かす結合テスト（TC-15d の自動化できる部分）。</summary>
public sealed class AnalyzeRecordingJobIntegrationTests(ITestOutputHelper output)
{
    [RealVideoFact]
    public async Task Analyze_real_recording_produces_numbered_matches_with_judgments()
    {
        using var queue = new JobQueue();
        var job = new AnalyzeRecordingJob(RealVideoFactAttribute.SamplePath, DetectionProfiles.Defaults, defaultMyFighter: null);

        var queued = queue.Enqueue(JobKind.Analyze, "解析", Path.GetFileName(job.InputPath), [job.InputPath], job.RunAsync);
        await queued.Completion.WaitAsync(TimeSpan.FromMinutes(30));

        Assert.Equal(JobState.Completed, queued.State);
        var result = Assert.IsType<AnalysisResult>(queued.Result);
        try
        {
            var matches = result.Matches.ToList();
            Assert.NotEmpty(matches);
            Assert.Equal(Enumerable.Range(1, matches.Count), matches.Select(m => m.MatchNo!.Value));
            Assert.All(matches, m => Assert.True(m.DurationSec > DetectionProfiles.StandardBattleMinSeconds));
            Assert.All(matches, m => Assert.NotNull(m.Info.Outcome));
            Assert.Equal(RecordingDateSource.CreationTime, result.Recording.RecordedAtSource);

            output.WriteLine($"録画日時 {result.Recording.RecordedAt:yyyy-MM-dd HH:mm:ss}・区間 {result.Segments.Count}・試合 {matches.Count}");
            foreach (var m in matches)
            {
                output.WriteLine($"#{m.MatchNo:000} {m.StartSec,8:F1}〜{m.EndSec,8:F1} 勝敗={m.Info.Outcome} GSP={m.Info.Gsp} 自分={m.Info.MyFighter} 相手={m.Info.OpponentFighter}");
            }
        }
        finally
        {
            result.Cleanup();
        }
    }
}
