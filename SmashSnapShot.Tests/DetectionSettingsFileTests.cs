using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>検出の設定ファイル（setting.xml）の書き出しと読み込みの検証（TC-08b）。</summary>
public sealed class DetectionSettingsFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));

    public DetectionSettingsFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => TestFolders.Delete(_dir);

    private static readonly DetectionParameters Custom = new(true, -60, 800, false, 30, 120, 25);

    [Fact]
    public void Written_file_reads_back_the_same_profile_and_values()
    {
        var path = Path.Combine(_dir, DetectionSettingsFile.DefaultFileName);

        DetectionSettingsFile.Write(path, DetectionProfile.Custom, Custom);
        var loaded = DetectionSettingsFile.Read(path);

        Assert.Equal(new DetectionSettings(DetectionProfile.Custom, Custom), loaded);
        Assert.Contains("<SilenceThresholdDb>-60</SilenceThresholdDb>", File.ReadAllText(path)); // 手で読める形
    }

    [Fact]
    public void Missing_items_use_the_standard_values()
    {
        var loaded = DetectionSettingsFile.Parse(
            "<SmashSnapShotSettings version=\"1\"><Detection><Profile>silence_only</Profile><BattleMinSeconds>30</BattleMinSeconds></Detection></SmashSnapShotSettings>");

        Assert.Equal(DetectionProfile.SilenceOnly, loaded.Profile);
        Assert.Equal(DetectionProfiles.Defaults with { BattleMinSeconds = 30 }, loaded.Custom);
    }

    [Theory]
    [InlineData("<SmashSnapShotSettings><Detection><SilenceThresholdDb>-10</SilenceThresholdDb></Detection></SmashSnapShotSettings>", "無音とみなす音量")]
    [InlineData("<SmashSnapShotSettings><Detection><BattleMinSeconds>abc</BattleMinSeconds></Detection></SmashSnapShotSettings>", "試合とみなす長さ")]
    [InlineData("<SmashSnapShotSettings><Detection><Profile>fast</Profile></Detection></SmashSnapShotSettings>", "検出プロファイル")]
    [InlineData("<SmashSnapShotSettings><Detection><SilenceEnabled>false</SilenceEnabled><BlackEnabled>false</BlackEnabled></Detection></SmashSnapShotSettings>", "少なくとも一方")]
    [InlineData("<SmashSnapShotSettings><Detection><BlackEnabled>yes</BlackEnabled></Detection></SmashSnapShotSettings>", "true か false")]
    [InlineData("<Other><Detection/></Other>", "設定ファイルではありません")]
    [InlineData("<SmashSnapShotSettings><Detection>", "XML として読めません")]
    [InlineData("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><SmashSnapShotSettings/>", "XML として読めません")]
    public void Invalid_files_are_rejected_with_a_reason(string xml, string reason)
    {
        var ex = Assert.Throws<DetectionSettingsFileException>(() => DetectionSettingsFile.Parse(xml));

        Assert.Contains(reason, ex.Message);
    }
}
