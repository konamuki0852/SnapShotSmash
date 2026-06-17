using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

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

    [Theory]
    [InlineData("ffmpeg の起動に失敗しました", "FFmpeg を起動できませんでした。")]
    [InlineData("Invalid data found when processing input", "この動画ファイルを読み込めませんでした。")]
    [InlineData("No space left on device", "ディスクの空き容量が不足している可能性があります。")]
    [InlineData("処理がタイムアウトしました", "処理が時間内に終わらず中断しました。")]
    [InlineData("オーバーレイ生成に失敗", "動画の書き出しに失敗しました。")]
    public void Describe_RoutesToExpectedSummary(string message, string expectedSummary)
    {
        var (summary, _, detail) = FriendlyError.Describe(new Exception(message));
        Assert.Equal(expectedSummary, summary);
        Assert.Equal(message, detail);
    }
}
