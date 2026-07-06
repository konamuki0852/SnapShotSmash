namespace SmashSnapShot.Wpf.Models.YouTube;

/// <summary>Google OAuth 2.0 の各エンドポイントと、認可 URL を組み立てる純粋ロジック。</summary>
public static class YouTubeAuthUrl
{
    public const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    /// <summary>アップロードのみの最小スコープ。</summary>
    public const string UploadScope = "https://www.googleapis.com/auth/youtube.upload";

    /// <summary>
    /// 認可 URL を作る。Authorization Code＋PKCE(S256)。offline＋consent でリフレッシュトークンを得る。
    /// </summary>
    public static string Build(string clientId, string redirectUri, string scope, string codeChallenge, string state)
    {
        var query = new (string Key, string Value)[]
        {
            ("client_id", clientId),
            ("redirect_uri", redirectUri),
            ("response_type", "code"),
            ("scope", scope),
            ("code_challenge", codeChallenge),
            ("code_challenge_method", "S256"),
            ("state", state),
            ("access_type", "offline"),
            ("prompt", "consent"),
        };
        return AuthEndpoint + "?" +
            string.Join("&", query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
    }
}
