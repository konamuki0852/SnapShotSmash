namespace SmashSnapShot.Wpf.Models.YouTube;

/// <summary>
/// 投稿の下書きテンプレートと公開範囲の既定（ENT-01 の YouTube。差し込みの語は <see cref="TokenResolver"/> で置き換える）。
/// </summary>
public sealed class YouTubeTemplateSettings
{
    public string TitleTemplate { get; set; } =
        "【スマブラSP】{自分キャラ} vs {相手キャラ} {勝敗}｜世界戦闘力 {世界戦闘力の万単位} 万 #shorts";

    public string DescriptionTemplate { get; set; } = "相手: {相手キャラ} ／ 結果: {勝敗} ／ 世界戦闘力: {世界戦闘力}";

    /// <summary>常に付けるタグ（自分/相手キャラは投稿時に自動で加える）。</summary>
    public List<string> FixedTags { get; set; } = ["スマブラSP", "shorts"];

    /// <summary>公開範囲の既定（unlisted / private / public）。</summary>
    public string DefaultPrivacy { get; set; } = "unlisted";

    /// <summary>
    /// 公開範囲を選べる（Google の審査を通った OAuth クライアントを使っている）。既定はオフで、投稿は限定公開に固定する
    /// （未審査のクライアントでは公開範囲が制限されるため）。
    /// </summary>
    public bool PrivacyChoiceAllowed { get; set; }
}
