using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>
/// YouTube Data API v3 の動画アップロード（レジューマブル・PRC-12）。認証は <see cref="YouTubeAuthService"/> に委譲。
/// 呼び出しはこのクライアント層に集約し、タイムアウト・エラー整形（ERR-08〜10）を持つ。
/// </summary>
public sealed class YouTubeUploadService
{
    private const string ResumableEndpoint =
        "https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status";

    // アップロードは長時間になり得るのでクライアント側タイムアウトは無効化し、CancellationToken で制御する。
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly YouTubeAuthService _auth = new();

    public static bool IsConfigured => YouTubeAuthService.IsConfigured;

    /// <summary>動画をアップロードし、成功したら動画 URL（https://youtu.be/ID）を返す。</summary>
    public async Task<string> UploadAsync(
        string filePath, YouTubeUploadMetadata metadata, IProgress<double>? progress, CancellationToken ct)
    {
        if (!File.Exists(filePath))
        {
            throw new YouTubeApiException(YouTubeErrorKind.Other, "アップロードする動画が見つかりません。");
        }

        var token = await _auth.GetAccessTokenAsync(ct);
        var fileLength = new FileInfo(filePath).Length;

        // ① レジューマブルセッション開始（メタ送信 → Location にセッション URL）
        var sessionUrl = await StartSessionAsync(token, metadata, fileLength, ct);

        // ② 本体を PUT（進捗つき）
        await using var fileStream = File.OpenRead(filePath);
        using var content = new ProgressStreamContent(fileStream, fileLength, progress);
        content.Headers.ContentType = new MediaTypeHeaderValue("video/*");

        using var put = new HttpRequestMessage(HttpMethod.Put, sessionUrl) { Content = content };
        put.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage resp;
        try
        {
            resp = await Http.SendAsync(put, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new YouTubeApiException(YouTubeErrorKind.Server, "YouTube への送信に失敗しました。", ex);
        }

        if (!resp.IsSuccessStatusCode)
        {
            throw await ToApiExceptionAsync(resp, ct);
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        var id = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        if (string.IsNullOrEmpty(id))
        {
            throw new YouTubeApiException(YouTubeErrorKind.Server, "アップロード結果（動画 ID）を取得できませんでした。");
        }
        return $"https://youtu.be/{id}";
    }

    private async Task<string> StartSessionAsync(string token, YouTubeUploadMetadata metadata, long fileLength, CancellationToken ct)
    {
        using var init = new HttpRequestMessage(HttpMethod.Post, ResumableEndpoint);
        init.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        init.Headers.TryAddWithoutValidation("X-Upload-Content-Length", fileLength.ToString());
        init.Headers.TryAddWithoutValidation("X-Upload-Content-Type", "video/*");
        init.Content = new StringContent(metadata.ToJson(), Encoding.UTF8, "application/json");

        HttpResponseMessage resp;
        try
        {
            resp = await Http.SendAsync(init, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            throw new YouTubeApiException(YouTubeErrorKind.Server, "YouTube への接続に失敗しました。", ex);
        }

        if (!resp.IsSuccessStatusCode)
        {
            throw await ToApiExceptionAsync(resp, ct);
        }
        return resp.Headers.Location?.ToString()
            ?? throw new YouTubeApiException(YouTubeErrorKind.Server, "アップロードセッションを開始できませんでした。");
    }

    // HTTP エラーを種別つき例外に整形。応答本文は API のエラー JSON（トークンを含まない）なので技術詳細に残す。
    private static async Task<YouTubeApiException> ToApiExceptionAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var body = "";
        try { body = await resp.Content.ReadAsStringAsync(ct); } catch { }

        var status = (int)resp.StatusCode;
        var kind = status switch
        {
            401 => YouTubeErrorKind.Auth,
            403 => body.Contains("quota", StringComparison.OrdinalIgnoreCase) ? YouTubeErrorKind.Quota : YouTubeErrorKind.Auth,
            429 => YouTubeErrorKind.Quota,
            >= 500 => YouTubeErrorKind.Server,
            _ => YouTubeErrorKind.Other,
        };
        var tail = body.Length > 400 ? body[..400] : body;
        return new YouTubeApiException(kind, $"YouTube API エラー ({status})：{tail}");
    }
}
