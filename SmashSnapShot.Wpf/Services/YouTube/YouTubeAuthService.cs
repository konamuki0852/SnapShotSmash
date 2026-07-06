using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>
/// YouTube アップロードのための OAuth 2.0（Authorization Code＋PKCE、インストールアプリのループバック方式）。
/// アクセストークンの取得・更新・初回認可・トークン保管をまとめる（PRC-11）。トークンはログに出さない。
/// </summary>
public sealed class YouTubeAuthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private string? _accessToken;
    private DateTimeOffset _accessExpiry;

    /// <summary>OAuth クライアント設定（利用者配置の JSON）があるか。</summary>
    public static bool IsConfigured => YouTubeClientConfig.Load() is not null;

    /// <summary>認可済み（リフレッシュトークンを保持）か。</summary>
    public static bool IsAuthorized => YouTubeTokenStore.HasToken;

    /// <summary>認可を解除（保存トークンを消す）。</summary>
    public static void SignOut() => YouTubeTokenStore.Clear();

    /// <summary>有効なアクセストークンを返す。必要ならリフレッシュ、無ければブラウザ認可を行う。</summary>
    public async Task<string> GetAccessTokenAsync(CancellationToken ct)
    {
        if (_accessToken is not null && DateTimeOffset.UtcNow < _accessExpiry - TimeSpan.FromMinutes(1))
        {
            return _accessToken;
        }

        var config = YouTubeClientConfig.Load()
            ?? throw new YouTubeApiException(YouTubeErrorKind.Auth, "YouTube の OAuth クライアント設定がありません。");

        var refresh = YouTubeTokenStore.LoadRefreshToken();
        if (refresh is not null)
        {
            try
            {
                return await RefreshAsync(config, refresh, ct);
            }
            catch (YouTubeApiException)
            {
                YouTubeTokenStore.Clear(); // リフレッシュ失効 → 再認可へ
            }
        }

        return await AuthorizeAsync(config, ct);
    }

    private async Task<string> RefreshAsync(YouTubeClientConfig config, string refreshToken, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = config.ClientId,
            ["client_secret"] = config.ClientSecret,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token",
        };
        var (access, _, expiresIn) = await PostTokenAsync(form, ct);
        StoreAccess(access, expiresIn);
        return access;
    }

    private async Task<string> AuthorizeAsync(YouTubeClientConfig config, CancellationToken ct)
    {
        var pkce = PkceCodes.Create();
        var state = PkceCodes.NewState();

        using var listener = new HttpListener();
        var redirect = $"http://127.0.0.1:{GetFreePort()}/";
        listener.Prefixes.Add(redirect);
        listener.Start();
        try
        {
            var url = YouTubeAuthUrl.Build(config.ClientId, redirect, YouTubeAuthUrl.UploadScope, pkce.Challenge, state);
            OpenBrowser(url);

            var code = await WaitForCodeAsync(listener, state, ct);

            var form = new Dictionary<string, string>
            {
                ["client_id"] = config.ClientId,
                ["client_secret"] = config.ClientSecret,
                ["code"] = code,
                ["code_verifier"] = pkce.Verifier,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = redirect,
            };
            var (access, refresh, expiresIn) = await PostTokenAsync(form, ct);
            if (!string.IsNullOrEmpty(refresh))
            {
                YouTubeTokenStore.SaveRefreshToken(refresh);
            }
            StoreAccess(access, expiresIn);
            return access;
        }
        finally
        {
            listener.Stop();
        }
    }

    // ループバックで認可コードを受け取る。ct でキャンセルされたら listener を止めて中断。
    private static async Task<string> WaitForCodeAsync(HttpListener listener, string expectedState, CancellationToken ct)
    {
        using var reg = ct.Register(() => { try { listener.Stop(); } catch { } });

        HttpListenerContext context;
        try
        {
            context = await listener.GetContextAsync();
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }

        var query = context.Request.QueryString;
        var error = query["error"];
        var code = query["code"];
        var state = query["state"];

        var (message, ok) = error is not null || code is null || state != expectedState
            ? ("認可に失敗しました。アプリに戻って操作してください。", false)
            : ("認可が完了しました。アプリに戻ってください。", true);
        await WriteResponseAsync(context, message);

        if (!ok)
        {
            throw new YouTubeApiException(YouTubeErrorKind.Auth,
                error is not null ? $"認可が拒否されました（{error}）。" : "認可応答が不正でした。");
        }
        return code!;
    }

    private static async Task WriteResponseAsync(HttpListenerContext context, string message)
    {
        var html = $"<html><head><meta charset=\"utf-8\"></head><body style=\"font-family:sans-serif;background:#14161A;color:#ECEFF4;text-align:center;padding-top:80px\"><h2>SmashSnapShot</h2><p>{WebUtility.HtmlEncode(message)}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    // トークンエンドポイントへ POST（form-urlencoded）。失敗は YouTubeApiException に整形（トークンはログに残さない）。
    private static async Task<(string Access, string? Refresh, int ExpiresIn)> PostTokenAsync(
        IDictionary<string, string> form, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try
        {
            resp = await Http.PostAsync(YouTubeAuthUrl.TokenEndpoint, new FormUrlEncodedContent(form), ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new YouTubeApiException(YouTubeErrorKind.Server, "認証サーバへの接続に失敗しました。", ex);
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var kind = (int)resp.StatusCode >= 500 ? YouTubeErrorKind.Server : YouTubeErrorKind.Auth;
            throw new YouTubeApiException(kind, $"トークン取得に失敗しました（{(int)resp.StatusCode}）。");
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var access = root.TryGetProperty("access_token", out var a) ? a.GetString() : null;
        if (string.IsNullOrEmpty(access))
        {
            throw new YouTubeApiException(YouTubeErrorKind.Auth, "アクセストークンを取得できませんでした。");
        }
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
        return (access, refresh, expiresIn);
    }

    private void StoreAccess(string access, int expiresIn)
    {
        _accessToken = access;
        _accessExpiry = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static void OpenBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
