namespace SmashSnapShot.Wpf.Models.YouTube;

/// <summary>投稿の下書き（利用者が確認・修正してから投稿する）。</summary>
public sealed record UploadDraft(string Title, string Description, IReadOnlyList<string> Tags, YouTubePrivacy Privacy);

/// <summary>
/// 投稿テンプレートを試合の値で埋めて下書きを作る（PRC-12 前段。純粋ロジック）。タグは固定タグ＋自分/相手キャラ（重複なし）で、
/// YouTube の上限（タイトル 100 文字・タグ合計 500 文字）に収める。
/// </summary>
public static class UploadDraftBuilder
{
    /// <summary>タイトルの上限文字数。</summary>
    public const int MaxTitleLength = 100;

    /// <summary>タグの合計の上限文字数（区切りのカンマを含めて数える）。</summary>
    public const int MaxTagsLength = 500;

    public static UploadDraft Build(YouTubeTemplateSettings template, TokenValues values, bool privacyLocked)
    {
        var title = TokenResolver.Resolve(template.TitleTemplate, values).Trim();
        if (title.Length > MaxTitleLength)
        {
            title = title[..MaxTitleLength];
        }

        var description = TokenResolver.Resolve(template.DescriptionTemplate, values).Trim();
        var tags = LimitTags(template.FixedTags.Concat([values.MyFighter, values.OpponentFighter]));
        var privacy = privacyLocked ? YouTubePrivacy.Unlisted : ParsePrivacy(template.DefaultPrivacy);
        return new UploadDraft(title, description, tags, privacy);
    }

    /// <summary>テンプレートの公開範囲（unlisted / private / public）を読む。未知は限定公開。</summary>
    public static YouTubePrivacy ParsePrivacy(string? token) => token switch
    {
        "private" => YouTubePrivacy.Private,
        "public" => YouTubePrivacy.Public,
        _ => YouTubePrivacy.Unlisted,
    };

    private static List<string> LimitTags(IEnumerable<string?> candidates)
    {
        var tags = new List<string>();
        var length = 0;
        foreach (var raw in candidates)
        {
            var tag = (raw ?? "").Trim().TrimStart('#').Trim();
            if (tag.Length == 0 || tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var added = tag.Length + (tags.Count > 0 ? 1 : 0);
            if (length + added > MaxTagsLength)
            {
                break;
            }

            tags.Add(tag);
            length += added;
        }

        return tags;
    }
}
