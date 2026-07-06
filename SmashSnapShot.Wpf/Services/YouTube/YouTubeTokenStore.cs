using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>
/// YouTube のリフレッシュトークンを **DPAPI（CurrentUser）で暗号化**してファイル保存する（ENT-07）。
/// 平文で持たず、ログにも出さない。復号は同一 Windows ユーザーのみ可能。
/// </summary>
public static class YouTubeTokenStore
{
    private static string TokenPath => Path.Combine(AppPaths.AppDataDir, "youtube_token.dat");

    public static bool HasToken => File.Exists(TokenPath);

    public static void SaveRefreshToken(string refreshToken)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppDataDir);
            var encrypted = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(refreshToken), optionalEntropy: null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(TokenPath, encrypted);
        }
        catch
        {
            // 保存失敗は致命的でない（次回は再認可になる）
        }
    }

    public static string? LoadRefreshToken()
    {
        try
        {
            if (!File.Exists(TokenPath))
            {
                return null;
            }

            var decrypted = ProtectedData.Unprotect(
                File.ReadAllBytes(TokenPath), optionalEntropy: null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch
        {
            return null; // 壊れている/別ユーザー → 再認可
        }
    }

    public static void Clear()
    {
        try { if (File.Exists(TokenPath)) File.Delete(TokenPath); } catch { }
    }
}
