using System.Security.Cryptography;
using System.Text;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Tests;

public class YouTubeOAuthTests
{
    [Fact]
    public void Pkce_challenge_is_base64url_sha256_of_verifier()
    {
        var pkce = PkceCodes.Create();

        var expected = PkceCodes.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(pkce.Verifier)));
        Assert.Equal(expected, pkce.Challenge);
        Assert.Equal(43, pkce.Verifier.Length); // 32 バイト → base64url 43 文字
        Assert.DoesNotContain('=', pkce.Challenge);
        Assert.DoesNotContain('+', pkce.Challenge);
        Assert.DoesNotContain('/', pkce.Challenge);
    }

    [Fact]
    public void Pkce_creates_distinct_values()
    {
        Assert.NotEqual(PkceCodes.Create().Verifier, PkceCodes.Create().Verifier);
        Assert.NotEqual(PkceCodes.NewState(), PkceCodes.NewState());
    }

    [Fact]
    public void AuthUrl_contains_required_parameters()
    {
        var url = YouTubeAuthUrl.Build("cid.apps", "http://127.0.0.1:5555/", YouTubeAuthUrl.UploadScope, "chal", "st4te");

        Assert.StartsWith(YouTubeAuthUrl.AuthEndpoint + "?", url);
        Assert.Contains("client_id=cid.apps", url);
        Assert.Contains("response_type=code", url);
        Assert.Contains("code_challenge=chal", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains("state=st4te", url);
        Assert.Contains("access_type=offline", url);
        Assert.Contains("prompt=consent", url);
        Assert.Contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A5555%2F", url); // URL エンコード
    }
}
