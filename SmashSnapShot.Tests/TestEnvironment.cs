using System.IO;
using System.Runtime.CompilerServices;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// テストの実行前に、アプリの管理データ（設定・ログ・サムネイル・YouTube の認可）の置き場所を一時フォルダへ差し替える。
/// 差し替えないと、テストのログや永続サムネが利用者の <c>%APPDATA%\SmashSnapShot</c> に書かれ、
/// 本物の YouTube 設定・認可を読んでしまう。
/// </summary>
internal static class TestEnvironment
{
    [ModuleInitializer]
    internal static void UseTemporaryAppData()
    {
        var dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", $"appdata-{Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable(AppPaths.DataDirVariable, dir);
    }
}
