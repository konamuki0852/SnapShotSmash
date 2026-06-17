using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

// E1のスモークテスト: テストプロジェクトが本体(SmashSnapShot.Wpf)を参照でき、
// xUnit ランナーが動くことを確認する。純ロジックの本格的なテストは E2 以降で拡充する。
public class FriendlyErrorTests
{
    [Fact]
    public void Describe_UnknownError_ReturnsGenericSummaryWithRawDetail()
    {
        var (summary, hint, detail) = FriendlyError.Describe(new InvalidOperationException("boom"));

        Assert.False(string.IsNullOrWhiteSpace(summary));
        Assert.False(string.IsNullOrWhiteSpace(hint));
        Assert.Equal("boom", detail); // Detail には生のメッセージがそのまま入る
    }

    [Fact]
    public void Describe_FfmpegLaunchFailure_MentionsFfmpeg()
    {
        var (summary, _, _) = FriendlyError.Describe(new Exception("ffmpeg の起動に失敗しました"));
        Assert.Contains("FFmpeg", summary);
    }
}
