using System.Text.Json;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Tests;

public class YouTubeUploadMetadataTests
{
    [Fact]
    public void ToJson_builds_snippet_and_status()
    {
        var meta = new YouTubeUploadMetadata
        {
            Title = "テスト動画",
            Description = "説明",
            Tags = ["スマブラSP", "マリオ"],
            Privacy = YouTubePrivacy.Unlisted,
        };

        using var doc = JsonDocument.Parse(meta.ToJson());
        var root = doc.RootElement;

        Assert.Equal("テスト動画", root.GetProperty("snippet").GetProperty("title").GetString());
        Assert.Equal("説明", root.GetProperty("snippet").GetProperty("description").GetString());
        Assert.Equal("20", root.GetProperty("snippet").GetProperty("categoryId").GetString());
        Assert.Equal("unlisted", root.GetProperty("status").GetProperty("privacyStatus").GetString());

        var tags = root.GetProperty("snippet").GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();
        Assert.Equal(["スマブラSP", "マリオ"], tags);
    }

    [Fact]
    public void ToJson_omits_tags_when_empty()
    {
        var meta = new YouTubeUploadMetadata { Title = "t", Privacy = YouTubePrivacy.Private };

        using var doc = JsonDocument.Parse(meta.ToJson());
        Assert.False(doc.RootElement.GetProperty("snippet").TryGetProperty("tags", out _));
        Assert.Equal("private", doc.RootElement.GetProperty("status").GetProperty("privacyStatus").GetString());
    }

    [Theory]
    [InlineData(YouTubePrivacy.Public, "公開")]
    [InlineData(YouTubePrivacy.Unlisted, "限定公開")]
    [InlineData(YouTubePrivacy.Private, "非公開")]
    public void PrivacyText_maps_japanese(YouTubePrivacy privacy, string expected)
        => Assert.Equal(expected, YouTubeUploadMetadata.PrivacyText(privacy));
}
