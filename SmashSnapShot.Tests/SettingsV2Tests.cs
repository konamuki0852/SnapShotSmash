using System.Text.Json;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>v2.0 の設定（v1.x からの引き継ぎ・プロファイル）、保存ルートの候補、エラー分類の検証（TC-09a, TC-21b）。</summary>
public class SettingsV2Tests
{
    // ---- 設定（ENT-01・PRC-21） ----

    [Fact]
    public void V1_settings_json_reads_with_v2_defaults_and_tuned_values_become_custom()
    {
        const string v1Json = """
            {
              "LastOpenFolder": "G:\\OBS",
              "LastSaveFolder": "G:\\リプレイ\\スマブラ\\10\\10",
              "SilenceEnabled": true, "BlackEnabled": true,
              "SilenceThresholdDb": -80, "SilenceHoldMs": 650, "BattleMinSeconds": 25,
              "BlackScanSeconds": 40, "BlackHoldMs": 50,
              "ManagedFiles": [ { "Path": "G:\\a.mp4", "Kind": "cut", "Uploaded": false, "Shorted": true, "Gsp": 16358470, "WinLose": "win" } ]
            }
            """;

        var settings = JsonSerializer.Deserialize<AppSettings>(v1Json)!;

        Assert.Null(settings.SaveRoot);
        Assert.False(settings.AskSaveFolderEveryTime);
        Assert.Equal(FileNameBuilder.DefaultPattern, settings.FileNamePattern);
        Assert.True(settings.NotifyOnJobComplete);
        Assert.Equal("unlisted", settings.YouTube.DefaultPrivacy);
        Assert.Equal(DetectionProfile.Custom, settings.Profile);
        Assert.Equal(new DetectionParameters(true, -80, 650, true, 40, 50, 25), settings.EffectiveDetection);
        Assert.Single(settings.ManagedFiles);
    }

    [Fact]
    public void Default_values_resolve_to_standard_and_profile_round_trips_through_json()
    {
        var settings = new AppSettings { BattleMinSeconds = 30 };
        Assert.Equal(DetectionProfile.Standard, settings.Profile);

        settings.Profile = DetectionProfile.SilenceOnly;
        var json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Contains("\"DetectionProfile\":\"silence_only\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("CustomDetection", json, StringComparison.Ordinal);
        Assert.Equal(DetectionProfile.SilenceOnly, restored.Profile);
        Assert.Equal(new DetectionParameters(true, -72, 500, false, 40, 50, 30), restored.EffectiveDetection);
    }

    [Fact]
    public void CustomDetection_setter_writes_each_value()
    {
        var settings = new AppSettings { CustomDetection = new DetectionParameters(false, -60, 100, true, 90, 200, 45) };

        Assert.Equal((false, -60, 100, true, 90, 200, 45),
            (settings.SilenceEnabled, settings.SilenceThresholdDb, settings.SilenceHoldMs, settings.BlackEnabled,
             settings.BlackScanSeconds, settings.BlackHoldMs, settings.BattleMinSeconds));
    }

    // ---- 保存ルートの候補（TC-21b） ----

    [Fact]
    public void Suggest_climbs_out_of_date_like_folders()
    {
        string[] cuts =
        [
            @"G:\リプレイ\スマブラ\10\10\a_001.mp4",
            @"G:\リプレイ\スマブラ\9_13\b_001.mp4",
            @"G:\リプレイ\スマブラ\8_23\c_001.mp4",
        ];

        Assert.Equal(@"G:\リプレイ\スマブラ", SaveRootSuggestion.Suggest(cuts, null));
        Assert.Equal(@"G:\リプレイ\スマブラ", SaveRootSuggestion.Suggest([], @"G:\リプレイ\スマブラ\10\10"));
        Assert.Equal(@"D:\clips", SaveRootSuggestion.Suggest([@"D:\clips\x.mp4"], null));
    }

    [Theory]
    [InlineData(new[] { @"G:\a\x.mp4", @"H:\b\y.mp4" }, null)]
    [InlineData(new[] { @"G:\10\x.mp4" }, null)]
    [InlineData(new string[0], null)]
    public void Suggest_returns_null_for_drive_roots_or_nothing(string[] cuts, string? last)
    {
        Assert.Null(SaveRootSuggestion.Suggest(cuts, last));
    }

    // ---- エラー分類（TC-09a） ----

    [Fact]
    public void Describe_routes_v2_errors()
    {
        Assert.Equal("試合データを読み書きできませんでした。", FriendlyError.Describe(new LibraryDbVersionException(9, 1)).Summary);
        Assert.Equal("試合データを読み書きできませんでした。", FriendlyError.Describe(new Microsoft.Data.Sqlite.SqliteException("disk I/O error", 10)).Summary);
        Assert.Equal("試合の保存先に書き込めません。", FriendlyError.Describe(new SaveRootUnavailableException(null, "未設定")).Summary);
        Assert.Equal("保存先に同じ名前のファイルが 2 件あります。", FriendlyError.Describe(new FileNameConflictException(["a", "b"])).Summary);
        Assert.Equal("ファイル名を変更できませんでした。試合情報は変更していません。",
            FriendlyError.Describe(new MatchFileRenameException("a", "b", new System.IO.IOException("in use"))).Summary);
    }
}
