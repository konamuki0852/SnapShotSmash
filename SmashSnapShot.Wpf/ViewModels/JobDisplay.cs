using SmashSnapShot.Wpf.Jobs;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ジョブの表示文言（SCR-13-I07 ジョブ表示・SCR-20 ジョブパネル）。純粋ロジック。</summary>
public static class JobDisplay
{
    /// <summary>行の右に出す状況（「あと約 1 分」「18 / 52 本」「待機中」など）。</summary>
    public static string StatusText(JobState state, JobProgress? progress) => state switch
    {
        JobState.Queued => "待機中",
        JobState.Completed => "完了",
        JobState.Failed => "失敗",
        JobState.Canceled => "中止",
        _ => RunningText(progress),
    };

    /// <summary>左ナビのジョブ表示に出す短い状況（「62%」「待機中」）。</summary>
    public static string ShortStatusText(JobState state, JobProgress? progress) =>
        state == JobState.Running && progress?.Fraction is double fraction ? $"{Percent(fraction)}%" : StatusText(state, progress);

    /// <summary>残り時間の目安（1 分未満も「あと約 1 分」とする）。</summary>
    public static string RemainingText(TimeSpan remaining) => $"あと約 {RoundUpMinutes(remaining)} 分";

    /// <summary>割合（0〜1）を百分率（0〜100 の整数）にする。</summary>
    public static int Percent(double fraction) => (int)Math.Round(Math.Clamp(fraction, 0, 1) * 100);

    /// <summary>
    /// 「すべて完了まで 約 n 分」。実行中のジョブの残りの最大で見積もる（種類ごとに並行して進むため）。
    /// 待機中のジョブがある、または残りの分からない実行中のジョブがあるときは見積もれないので null。
    /// </summary>
    public static string? TotalRemainingText(IEnumerable<(JobState State, JobProgress? Progress)> active)
    {
        var longest = TimeSpan.Zero;
        var any = false;
        foreach (var (state, progress) in active)
        {
            if (state != JobState.Running || progress?.Remaining is not TimeSpan remaining)
            {
                return null;
            }

            any = true;
            longest = remaining > longest ? remaining : longest;
        }

        return any ? $"すべて完了まで 約 {RoundUpMinutes(longest)} 分" : null;
    }

    /// <summary>完了したジョブの結果を見に行くリンクの文言（SCR-20-I03・通知）。</summary>
    public static string ResultActionLabel(JobKind kind) => kind switch
    {
        JobKind.Analyze => "確認する",
        JobKind.Render or JobKind.Upload => "ショート一覧で見る",
        _ => "ライブラリで見る",
    };

    private static string RunningText(JobProgress? progress)
    {
        if (progress is null)
        {
            return "開始しています";
        }

        if (progress is { Current: int current, Total: int total })
        {
            return $"{current} / {total} 本";
        }

        if (progress.Remaining is TimeSpan remaining)
        {
            return RemainingText(remaining);
        }

        if (progress.Fraction is double fraction)
        {
            return $"{Percent(fraction)}%";
        }

        return progress.Stage ?? "処理中";
    }

    private static int RoundUpMinutes(TimeSpan span) => Math.Max(1, (int)Math.Ceiling(span.TotalMinutes));
}
