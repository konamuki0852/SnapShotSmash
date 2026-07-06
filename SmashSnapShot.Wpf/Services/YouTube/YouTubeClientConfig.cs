using System.IO;
using System.Text.Json;

namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>
/// YouTube アップロード用の OAuth クライアント資格情報（client_id/secret）。
/// **リポジトリ・配布物には含めない**。利用者が Google Cloud で作成したデスクトップ用 OAuth クライアントの
/// JSON を <see cref="ConfigPath"/> に配置する（Google のダウンロード形式 installed/web に対応）。アプリは読み取りのみ。
/// </summary>
public sealed record YouTubeClientConfig(string ClientId, string ClientSecret)
{
    public static string ConfigPath => Path.Combine(AppPaths.AppDataDir, "youtube_client.json");

    /// <summary>設定 JSON を読む。無い/不正なら null。</summary>
    public static YouTubeClientConfig? Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            var root = doc.RootElement;
            var node =
                root.TryGetProperty("installed", out var installed) ? installed :
                root.TryGetProperty("web", out var web) ? web :
                root;

            var id = node.TryGetProperty("client_id", out var cid) ? cid.GetString() : null;
            var secret = node.TryGetProperty("client_secret", out var cs) ? cs.GetString() : null;
            return string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret) ? null : new YouTubeClientConfig(id, secret);
        }
        catch
        {
            return null;
        }
    }
}
