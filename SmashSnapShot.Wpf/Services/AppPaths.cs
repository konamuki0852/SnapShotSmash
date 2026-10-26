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

    /// <summary>ユーザーデータ基点を差し替える環境変数（開発中の動作確認で、本来の設定・試合データに触れないため）。</summary>
    public const string DataDirVariable = "SMASHSNAPSHOT_DATA_DIR";

    /// <summary>
    /// ユーザーデータ基点（<c>%APPDATA%\SmashSnapShot</c>）。設定・試合データ・プリセットの保存先。
    /// 環境変数 <see cref="DataDirVariable"/> があればそのフォルダを使う。
    /// </summary>
    public static string AppDataDir =>
        Environment.GetEnvironmentVariable(DataDirVariable) is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

    /// <summary>処理ごとの一意な一時作業フォルダ（<c>%TEMP%\SmashSnapShot\{GUID}</c>）。作成はしない。</summary>
    public static string NewWorkDir() => Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));

    /// <summary>ショート動画化の一時フォルダ（対戦カード・サムネ等）。存在しなければ作成して返す。</summary>
    public static string EnsureShortFormTempDir()
    {
        var dir = Path.Combine(TempRoot, "shortform");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>GSP 抽出のフレーム・切り出しデバッグ画像の一時フォルダ。存在しなければ作成して返す。</summary>
    public static string EnsureGspTempDir()
    {
        var dir = Path.Combine(TempRoot, "gsp");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// 作成動画ファイル管理（ファイル管理画面）向けの軽量サムネイル保存先（<c>%APPDATA%\SmashSnapShot\thumbs</c>）。
    /// 一時フォルダ（%TEMP%）と違い時間経過やアプリ再起動で消えない永続領域に置く。
    /// 動画作成時（カット保存・ショート書き出し）に生成済みの画像をここへ複製しておくことで、
    /// ファイル管理画面を開くたびに動画本体からサムネを都度抽出する（重い）のを避ける。
    /// </summary>
    public static string EnsureManagedThumbsDir()
    {
        var dir = Path.Combine(AppDataDir, "thumbs");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
