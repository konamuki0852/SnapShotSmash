using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// アプリが使うフォルダ名・パスの集約。一時領域（%TEMP%）と
/// ユーザーデータ（%APPDATA%）のサブフォルダ名をここに一本化し、文字列リテラルの散在を防ぐ。
/// </summary>
public static class AppPaths
{
    /// <summary>製品名。一時/設定フォルダのサブフォルダ名、エラーダイアログの見出しに使う。</summary>
    public const string AppName = "SmashSnapShot";

    /// <summary>一時作業フォルダの基点（<c>%TEMP%\SmashSnapShot</c>）。</summary>
    public static string TempRoot => Path.Combine(Path.GetTempPath(), AppName);

    /// <summary>ユーザーデータ基点（<c>%APPDATA%\SmashSnapShot</c>）。設定やプリセットの保存先。</summary>
    public static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    /// <summary>処理ごとの一意な一時作業フォルダ（<c>%TEMP%\SmashSnapShot\{GUID}</c>）。作成はしない。</summary>
    public static string NewWorkDir() => Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));

    /// <summary>ショート動画化の一時フォルダ（対戦カード・サムネ等）。存在しなければ作成して返す。</summary>
    public static string EnsureShortFormTempDir()
    {
        var dir = Path.Combine(TempRoot, "shortform");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>ファイル管理画面のサムネキャッシュ（<c>%TEMP%\SmashSnapShot\filemanager</c>）。存在しなければ作成して返す。</summary>
    public static string EnsureFileManagerThumbDir()
    {
        var dir = Path.Combine(TempRoot, "filemanager");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
