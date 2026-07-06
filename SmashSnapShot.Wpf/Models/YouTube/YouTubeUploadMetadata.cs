using System.Text.Json.Nodes;

namespace SmashSnapShot.Wpf.Models.YouTube;

/// <summary>YouTube 動画の公開範囲。</summary>
public enum YouTubePrivacy
{
    Private,
    Unlisted,
    Public,
}

/// <summary>
/// videos.insert に渡すメタ情報（snippet / status）。ToJson は API 仕様どおりの JSON を返す（純粋・テスト対象）。
/// </summary>
public sealed class YouTubeUploadMetadata
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>カテゴリ ID。既定 20 = Gaming。</summary>
    public string CategoryId { get; init; } = "20";

    public YouTubePrivacy Privacy { get; init; } = YouTubePrivacy.Private;

    public string ToJson()
    {
        var snippet = new JsonObject
        {
            ["title"] = Title,
            ["description"] = Description,
            ["categoryId"] = CategoryId,
        };
        if (Tags.Count > 0)
        {
            var tags = new JsonArray();
            foreach (var tag in Tags)
            {
                tags.Add(tag);
            }
            snippet["tags"] = tags;
        }

        var root = new JsonObject
        {
            ["snippet"] = snippet,
            ["status"] = new JsonObject { ["privacyStatus"] = Privacy.ToString().ToLowerInvariant() },
        };
        return root.ToJsonString();
    }

    /// <summary>公開範囲の日本語表示。</summary>
    public static string PrivacyText(YouTubePrivacy privacy) => privacy switch
    {
        YouTubePrivacy.Public => "公開",
        YouTubePrivacy.Unlisted => "限定公開",
        _ => "非公開",
    };
}
