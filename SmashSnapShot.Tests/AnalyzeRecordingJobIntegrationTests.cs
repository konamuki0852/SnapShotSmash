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
                output.WriteLine($"#{m.MatchNo:000} {m.StartSec,8:F1}〜{m.EndSec,8:F1} 勝敗={m.Info.Outcome} GSP={m.Info.Gsp} 総合={m.Info.TotalGsp} 自分={m.Info.MyFighter} 相手={m.Info.OpponentFighter}");
            }

            await SaveFirstTwoMatchesAsync(queue, result);
        }
        finally
        {
            result.Cleanup();
        }
    }

    // 解析結果から先頭 2 試合を一時の保存ルートへ保存し、ファイル・サムネ・試合 DB を確かめる（TC-01 の自動化できる部分）。
    private async Task SaveFirstTwoMatchesAsync(JobQueue queue, AnalysisResult result)
    {
        var root = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
        using var db = SmashSnapShot.Wpf.Data.LibraryDb.OpenInMemory();
        var repository = new SmashSnapShot.Wpf.Data.MatchRepository(db);
        try
        {
            var selected = result.Matches.Take(2).Select(m => (m, m.Info)).ToList();
            var plan = SavePlanner.Create(result, selected, root, FileNameBuilder.DefaultPattern, null, File.Exists);
            var save = new SaveMatchesJob(result, plan.Items, repository);
            var job = queue.Enqueue(JobKind.Save, "保存", "2 試合", [.. plan.Items.Select(i => i.TargetPath)], save.RunAsync);
            await job.Completion.WaitAsync(TimeSpan.FromMinutes(30));

            Assert.Equal(JobState.Completed, job.State);
            var outcome = Assert.IsType<SaveOutcome>(job.Result);
            Assert.Empty(outcome.Failures);
            Assert.Equal(2, outcome.SavedMatchIds.Count);
            Assert.All(plan.Items, i => Assert.True(File.Exists(i.TargetPath), i.TargetPath));
            Assert.Empty(Directory.GetFiles(plan.Folder, "*.partial.mp4"));
            Assert.StartsWith(Path.Combine(root, "カット", result.Recording.RecordedAt.ToString("yyyy")), plan.Folder, StringComparison.Ordinal);

            // 確認画面からの保存は元の録画を分割の記録に manual で残す（TC-26j）
            Assert.Equal(result.Recording.Path, Assert.Single(repository.SplitRecords()).Path);

            var stored = repository.List(new MatchQuery { Sort = MatchSort.OldestFirst });
            Assert.Equal(plan.Items.Select(i => i.TargetPath), stored.Select(m => m.ClipPath));
            Assert.All(stored, m =>
            {
                var expected = result.Recording.RecordedAt.AddSeconds(m.StartSec!.Value);
                Assert.Equal(expected.AddTicks(-(expected.Ticks % TimeSpan.TicksPerSecond)), m.PlayedAt); // DB は秒精度
            });
            foreach (var m in stored)
            {
                output.WriteLine($"保存 #{m.MatchNo:000} {Path.GetFileName(m.ClipPath)} {new FileInfo(m.ClipPath).Length / 1_000_000} MB サムネ={(m.ThumbPath is not null ? "あり" : "なし")}");
            }

            // 保存した試合ファイルから判定し直しても（ファイルモード）、解析時（範囲モード）と同じ勝敗になる（TC-15e の自動化できる部分）。
            var rejudge = new RejudgeMatchesJob(stored, JudgeItems.All, new MatchInfoUpdater(repository), defaultMyFighter: null);
            var rejudgeJob = queue.Enqueue(JobKind.Rejudge, "判定し直す", "2 試合", rejudge.Keys, rejudge.RunAsync);
            await rejudgeJob.Completion.WaitAsync(TimeSpan.FromMinutes(30));
            Assert.Equal(JobState.Completed, rejudgeJob.State);
            var rejudged = Assert.IsType<RejudgeOutcome>(rejudgeJob.Result);
            Assert.Empty(rejudged.Failures);
            output.WriteLine($"判定し直し: 変更 {rejudged.Changed}・変更なし {rejudged.Unchanged}・読めず {rejudged.Unreadable}");
            var after = repository.List(new MatchQuery { Sort = MatchSort.OldestFirst });
            Assert.Equal(stored.Select(m => m.Info.Outcome), after.Select(m => m.Info.Outcome));
            Assert.All(after, m => Assert.True(File.Exists(m.ClipPath)));
            foreach (var m in after)
            {
                output.WriteLine($"判定し直し後 #{m.MatchNo:000} {Path.GetFileName(m.ClipPath)} 勝敗={m.Info.Outcome} GSP={m.Info.Gsp} 総合={m.Info.TotalGsp} 自分={m.Info.MyFighter} 相手={m.Info.OpponentFighter}");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
