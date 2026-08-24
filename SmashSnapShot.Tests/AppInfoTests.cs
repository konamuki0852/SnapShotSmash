using SmashSnapShot.Wpf;

namespace SmashSnapShot.Tests;

public class AppInfoTests
{
    [Fact]
    public void Version_ReadsBuildFileVersion_NotHardcoded()
    {
        // csproj の FileVersion をビルドが埋め込み、AppInfo が実行時に読む。
        // ビルド番号(末尾)に依存しないよう、形式と公開SemVer部のみ検証する。
        Assert.Equal(4, AppInfo.Version.Split('.').Length); // Major.Minor.Fix.Debug
        Assert.StartsWith("1.0.0", AppInfo.Version);          // 公開版 1.0.0
    }
}
