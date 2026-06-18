using System.Reflection;

namespace SmashSnapShot.Wpf;

/// <summary>
/// アプリのバージョン。**単一の出所はプロジェクトファイル（csproj）の FileVersion**で、
/// ここでは実行時にそれを読むだけ（ハードコードしない）。
/// 形式は Major.Minor.Fix.Debug。公開版は SemVer（Major.Minor.Fix、初期 0.1.0）、
/// 末尾 Debug はコード変更ごとに +1。
/// </summary>
public static class AppInfo
{
    /// <summary>表示用バージョン文字列（ビルドが埋め込んだ FileVersion）。</summary>
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version
        ?? "0.0.0.0";
}
