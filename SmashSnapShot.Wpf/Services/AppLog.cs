using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 軽量なローカルログ。処理済み例外などの技術詳細を <c>%APPDATA%\SmashSnapShot\logs\app.log</c> に追記する。
/// ユーザーには <see cref="FriendlyError"/> の要約を見せ、原因調査用の詳細（型・スタックトレース）はここに残す。
/// 方針: ベストエフォート（書き込み失敗してもアプリ動作に影響させない）／スレッドセーフ／サイズ上限で自動ローテーション。
/// ログは端末内のみ。外部送信は一切行わない（PRIVACY.md）。
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private const long MaxBytes = 1_000_000; // 1MB を超えたら1世代だけ退避

    private static string LogPath
    {
        get
        {
            var dir = Path.Combine(AppPaths.AppDataDir, "logs");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "app.log");
        }
    }

    /// <summary>処理済み例外を記録する（ユーザーには別途 FriendlyError の要約を見せる前提）。</summary>
    public static void Error(string context, Exception ex) =>
        Write("ERROR", $"{context}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex}");

    /// <summary>調査のために残しておく判断（録画ごとの検出のしかた等）。</summary>
    public static void Info(string context, string message) => Write("INFO", $"{context}: {message}");

    /// <summary>想定内だが記録しておきたい事象（フォールバック・無視した失敗など）。</summary>
    public static void Warn(string context, string message) => Write("WARN", $"{context}: {message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var path = LogPath;
                RotateIfNeeded(path);
                File.AppendAllText(path,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // ログ書き込み失敗はアプリ動作に影響させない
        }
    }

    private static void RotateIfNeeded(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
            {
                var bak = path + ".1";
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(path, bak);
            }
        }
        catch { /* ローテーション失敗は無視（追記は継続） */ }
    }
}
