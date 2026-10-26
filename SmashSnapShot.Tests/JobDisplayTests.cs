using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>ジョブの表示文言の検証（TC-19e）。</summary>
public class JobDisplayTests
{
    public static TheoryData<JobState, JobProgress?, string> StatusCases => new()
    {
        { JobState.Queued, null, "待機中" },
        { JobState.Running, null, "開始しています" },
        { JobState.Running, new JobProgress(0.35, Current: 18, Total: 52), "18 / 52 本" },
        { JobState.Running, new JobProgress(0.62, Remaining: TimeSpan.FromSeconds(70)), "あと約 2 分" },
        { JobState.Running, new JobProgress(0.62, Remaining: TimeSpan.FromSeconds(20)), "あと約 1 分" },
        { JobState.Running, new JobProgress(0.624), "62%" },
        { JobState.Running, new JobProgress(null, "準備しています"), "準備しています" },
        { JobState.Completed, null, "完了" },
        { JobState.Failed, null, "失敗" },
        { JobState.Canceled, null, "中止" },
    };

    [Theory]
    [MemberData(nameof(StatusCases))]
    public void StatusText_describes_state_and_progress(JobState state, JobProgress? progress, string expected)
    {
        Assert.Equal(expected, JobDisplay.StatusText(state, progress));
    }

    [Fact]
    public void ShortStatusText_prefers_percent_while_running()
    {
        Assert.Equal("35%", JobDisplay.ShortStatusText(JobState.Running, new JobProgress(0.35, Current: 18, Total: 52)));
        Assert.Equal("待機中", JobDisplay.ShortStatusText(JobState.Queued, null));
    }

    [Fact]
    public void TotalRemainingText_uses_the_longest_running_job()
    {
        var text = JobDisplay.TotalRemainingText(
        [
            (JobState.Running, new JobProgress(0.5, Remaining: TimeSpan.FromMinutes(1))),
            (JobState.Running, new JobProgress(0.1, Remaining: TimeSpan.FromSeconds(150))),
        ]);

        Assert.Equal("すべて完了まで 約 3 分", text);
    }

    [Fact]
    public void TotalRemainingText_is_unknown_with_queued_or_unestimated_jobs()
    {
        var running = (JobState.Running, (JobProgress?)new JobProgress(0.5, Remaining: TimeSpan.FromMinutes(1)));

        Assert.Null(JobDisplay.TotalRemainingText([running, (JobState.Queued, null)]));
        Assert.Null(JobDisplay.TotalRemainingText([running, (JobState.Running, new JobProgress(0.2))]));
        Assert.Null(JobDisplay.TotalRemainingText([]));
    }

    [Theory]
    [InlineData(JobKind.Analyze, "確認する")]
    [InlineData(JobKind.Save, "ライブラリで見る")]
    [InlineData(JobKind.Rejudge, "ライブラリで見る")]
    [InlineData(JobKind.Import, "ライブラリで見る")]
    [InlineData(JobKind.Render, "ショート一覧で見る")]
    [InlineData(JobKind.Upload, "ショート一覧で見る")]
    public void ResultActionLabel_points_to_the_result_page(JobKind kind, string expected)
    {
        Assert.Equal(expected, JobDisplay.ResultActionLabel(kind));
    }
}
