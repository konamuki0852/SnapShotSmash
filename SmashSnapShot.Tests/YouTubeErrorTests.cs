using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Tests;

public class YouTubeErrorTests
{
    [Theory]
    [InlineData(YouTubeErrorKind.Auth, "YouTube の認証に失敗しました。")]
    [InlineData(YouTubeErrorKind.Quota, "YouTube のアップロード上限に達した可能性があります。")]
    [InlineData(YouTubeErrorKind.Server, "YouTube への通信に失敗しました。")]
    [InlineData(YouTubeErrorKind.Other, "YouTube への操作に失敗しました。")]
    public void Describe_maps_youtube_error_kind(YouTubeErrorKind kind, string expectedSummary)
    {
        var (summary, hint, _) = FriendlyError.Describe(new YouTubeApiException(kind, "raw detail"));

        Assert.Equal(expectedSummary, summary);
        Assert.False(string.IsNullOrEmpty(hint));
    }
}
