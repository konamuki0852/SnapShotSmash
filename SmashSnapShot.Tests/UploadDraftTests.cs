using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Tests;

/// <summary>投稿の下書き（TC-12f）と、ショートの出力名の重複回避の検証。</summary>
public class UploadDraftTests
{
    private static readonly TokenValues Values = new("ダークサムス", "プリン", 16358470, MatchOutcome.Win, new DateTime(2026, 10, 10), 52);

    [Fact]
    public void Build_fills_template_and_adds_fighter_tags_without_duplicates()
    {
        var template = new YouTubeTemplateSettings { FixedTags = ["スマブラSP", "#プリン", "shorts"] };

        var draft = UploadDraftBuilder.Build(template, Values, privacyLocked: false);

        Assert.Equal("【スマブラSP】プリン vs ダークサムス 勝利｜世界戦闘力 1635 万 #shorts", draft.Title);
        Assert.Equal("相手: ダークサムス ／ 結果: 勝利 ／ 世界戦闘力: 16,358,470", draft.Description);
        Assert.Equal(["スマブラSP", "プリン", "shorts", "ダークサムス"], draft.Tags);
        Assert.Equal(YouTubePrivacy.Unlisted, draft.Privacy);
    }

    [Fact]
    public void Build_limits_title_and_tags_and_locks_privacy()
    {
        var template = new YouTubeTemplateSettings
        {
            TitleTemplate = new string('あ', 120),
            FixedTags = [.. Enumerable.Range(0, 100).Select(i => $"tag{i:000}x")],
            DefaultPrivacy = "public",
        };

        var draft = UploadDraftBuilder.Build(template, Values, privacyLocked: true);

        Assert.Equal(UploadDraftBuilder.MaxTitleLength, draft.Title.Length);
        Assert.True(string.Join(",", draft.Tags).Length <= UploadDraftBuilder.MaxTagsLength);
        Assert.Equal(YouTubePrivacy.Unlisted, draft.Privacy);
        Assert.Equal(YouTubePrivacy.Public, UploadDraftBuilder.Build(template, Values, privacyLocked: false).Privacy);
    }

    [Theory]
    [InlineData("private", YouTubePrivacy.Private)]
    [InlineData("public", YouTubePrivacy.Public)]
    [InlineData("unlisted", YouTubePrivacy.Unlisted)]
    [InlineData("garbage", YouTubePrivacy.Unlisted)]
    [InlineData(null, YouTubePrivacy.Unlisted)]
    public void ParsePrivacy_defaults_to_unlisted(string? token, YouTubePrivacy expected)
    {
        Assert.Equal(expected, UploadDraftBuilder.ParsePrivacy(token));
    }

    [Fact]
    public void Unique_appends_number_until_free()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\s\a_Y.mp4", @"C:\s\a_Y (2).mp4" };

        Assert.Equal(@"C:\s\b_Y.mp4", SavePathRule.Unique(@"C:\s\b_Y.mp4", taken.Contains));
        Assert.Equal(@"C:\s\a_Y (3).mp4", SavePathRule.Unique(@"C:\s\a_Y.mp4", taken.Contains));
    }
}
