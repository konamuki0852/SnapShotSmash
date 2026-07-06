using System.Security.Cryptography;
using System.Text;

namespace SmashSnapShot.Wpf.Models.YouTube;

/// <summary>
/// OAuth 2.0 PKCE の code_verifier / code_challenge(S256)。認可コード横取り対策。
/// verifier はランダム、challenge = base64url(SHA256(verifier))。
/// </summary>
public sealed record PkceCodes(string Verifier, string Challenge)
{
    public static PkceCodes Create()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32)); // 43 文字
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return new PkceCodes(verifier, challenge);
    }

    /// <summary>CSRF 対策の state 値。</summary>
    public static string NewState() => Base64Url(RandomNumberGenerator.GetBytes(16));

    /// <summary>URL セーフな base64（パディング除去・+/ を -_ に）。</summary>
    public static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
