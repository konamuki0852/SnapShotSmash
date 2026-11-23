using System.IO;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>設定（SCR-19）の検証: 変えた値の保存・入力の制約・連携・再構築（TC-08a）。</summary>
public sealed class SettingsPageViewModelTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private int _saves;

    public SettingsPageViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _host = AppHost.Start(_settings, () => _saves++, Path.Combine(_dir, "library.db"), uiContext: null);
        _shell = new ShellViewModel(_host, () => Task.FromResult(true));
    }

    public void Dispose()
    {
        _host.Jobs.ShutdownAsync(Timeout).GetAwaiter().GetResult();
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    private SettingsPageViewModel Page => _shell.SettingsPage;

    // ---- 検出 ----

    [Fact]
    public void Detection_values_change_only_in_custom()
    {
        Page.SilenceThresholdDb = -50;
        Assert.Equal(DetectionProfiles.StandardSilenceThresholdDb, Page.SilenceThresholdDb);

        Page.Profile = DetectionProfile.Custom;
        Page.SilenceThresholdDb = -50.4;

        Assert.Equal("custom", _settings.DetectionProfileToken);
        Assert.Equal(-50, _settings.SilenceThresholdDb);
        Assert.True(_saves >= 2);
    }

    [Fact]
    public void Detection_keeps_silence_or_black_on()
    {
        Page.Profile = DetectionProfile.Custom;

        Page.SilenceEnabled = false;
        Page.BlackEnabled = false;

        Assert.False(_settings.SilenceEnabled);
        Assert.True(_settings.BlackEnabled);
        Assert.NotNull(Page.DetectionError);
    }

    [Fact]
    public void Battle_length_is_shared_and_reset_restores_defaults()
    {
        Page.BattleMinSeconds = 30;
        Assert.Equal(30, _settings.EffectiveDetection.BattleMinSeconds);

        Page.Profile = DetectionProfile.Custom;
        Page.BlackHoldMs = 300;
        Page.ResetDetectionCommand.Execute(null);

        Assert.Equal(DetectionProfiles.Defaults, _settings.CustomDetection);
    }

    // ---- 保存先と命名 ----

    [Fact]
    public void Detection_settings_can_be_exported_and_imported_from_a_file()
    {
        var path = Path.Combine(_dir, "setting.xml");
        string? suggested = null;
        Page.PickSaveFile = (_, _, fileName) => { suggested = fileName; return path; };
        Page.PickFile = (_, _, _) => path;
        Page.Profile = DetectionProfile.Custom;
        Page.SilenceThresholdDb = -60;
        Page.BattleMinSeconds = 30;

        Page.ExportDetectionCommand.Execute(null);
        Assert.Equal("setting.xml", suggested);
        Assert.True(File.Exists(path));

        Page.Profile = DetectionProfile.Standard;
        Page.ResetDetectionCommand.Execute(null);
        Page.ImportDetectionCommand.Execute(null);

        Assert.Equal(DetectionProfile.Custom, Page.Profile);
        Assert.Equal(-60, Page.SilenceThresholdDb);
        Assert.Equal(30, _settings.BattleMinSeconds);
        Assert.Equal("custom", _settings.DetectionProfileToken);
        Assert.False(_shell.Toast!.IsError);
    }

    [Fact]
    public void Invalid_settings_file_changes_nothing()
    {
        var path = Path.Combine(_dir, "setting.xml");
        File.WriteAllText(path, "<SmashSnapShotSettings><Detection><Profile>custom</Profile><SilenceHoldMs>99999</SilenceHoldMs></Detection></SmashSnapShotSettings>");
        Page.PickFile = (_, _, _) => path;
        var saves = _saves;

        Page.ImportDetectionCommand.Execute(null);

        Assert.Equal(DetectionProfile.Standard, Page.Profile);
        Assert.Equal(DetectionProfiles.StandardSilenceHoldMs, _settings.SilenceHoldMs);
        Assert.Equal(saves, _saves);
        Assert.True(_shell.Toast!.IsError);
        Assert.Contains("無音の最短継続", _shell.Toast.Message);
    }

    [Fact]
    public void Save_root_is_set_only_when_writable()
    {
        var root = Path.Combine(_dir, "root");
        Page.SetSaveRoot(root);
        Assert.Equal((root, true), (Page.SaveRootText, Page.HasSaveRoot));
        Assert.False(_shell.NeedsSetup);

        var file = Path.Combine(_dir, "file.txt");
        File.WriteAllText(file, "");
        Page.SetSaveRoot(file);

        Assert.NotNull(Page.SaveRootError);
        Assert.Equal(root, _settings.SaveRoot);
    }

    [Fact]
    public void File_name_parts_can_be_reordered_and_excluded()
    {
        Assert.Equal(["録画名", "番号", "世界戦闘力", "勝敗"], Page.NameParts.Select(p => p.Label));
        Assert.False(Page.MoveNamePartLeftCommand.CanExecute(Page.NameParts[0]));

        Page.MoveNamePartLeftCommand.Execute(Page.NameParts[3]);
        Page.NameParts.Single(p => p.Label == "世界戦闘力").IsIncluded = false;

        Assert.Equal("{録画名}_{番号}_{勝敗}", _settings.FileNamePattern);
        Assert.Equal("例: 2026-10-10 17-17-41_052_W.mp4", Page.FileNameExample);
    }

    // ---- ショートの既定 ----

    [Fact]
    public void Short_defaults_start_from_studio_defaults()
    {
        Page.ShortFps = 60;

        var shortForm = _settings.ShortForm;
        Assert.True(shortForm.HasData);
        Assert.Equal(PresetCatalog.Get(ShortFormPreset.YouTubeShorts).TitleH, shortForm.TitleH);

        Page.ShortTitleText = "100日後に\n{相手キャラ}戦";
        Page.ShortPreset = PresetCatalog.Get(ShortFormPreset.X);

        Assert.Equal(["100日後に", "{相手キャラ}戦"], shortForm.TitleLines.Select(l => l.Text));
        Assert.Equal((ShortFormPreset.X, PresetCatalog.Get(ShortFormPreset.X).TitleH, 60), (shortForm.Preset, shortForm.TitleH, shortForm.Fps));
    }

    [Fact]
    public async Task Bgm_default_is_chosen_with_its_length_and_can_be_cleared()
    {
        var bgm = Path.Combine(_dir, "bgm.mp3");
        Page.PickFile = (_, _, _) => bgm;
        Page.ProbeDuration = _ => Task.FromResult(95.5);

        await Page.ChooseBgmCommand.ExecuteAsync(null);

        Assert.Equal((bgm, 0d, 95.5), (_settings.ShortForm.BgmPath, _settings.ShortForm.BgmInSec, _settings.ShortForm.BgmOutSec));
        Assert.Equal("bgm.mp3", Page.ShortBgmText);

        Page.ClearBgmCommand.Execute(null);
        Assert.Null(_settings.ShortForm.BgmPath);
        Assert.Equal("なし", Page.ShortBgmText);
    }

    // ---- YouTube 連携 ----

    [Fact]
    public void Upload_template_is_saved_in_normalized_form()
    {
        Page.FixedTagsText = "#スマブラSP, shorts、VIP, vip";
        Page.DefaultPrivacy = YouTubePrivacy.Private;
        Page.PrivacyChoiceAllowed = true;

        Assert.Equal(["スマブラSP", "shorts", "VIP"], _settings.YouTube.FixedTags);
        Assert.Equal("スマブラSP, shorts, VIP", Page.FixedTagsText);
        Assert.Equal(("private", true), (_settings.YouTube.DefaultPrivacy, _settings.YouTube.PrivacyChoiceAllowed));
    }

    [Fact]
    public async Task Connect_and_disconnect_update_the_state()
    {
        Page.IsYouTubeConfigured = true;
        Page.IsYouTubeAuthorized = false;

        Page.Authorize = _ => throw new InvalidOperationException("拒否");
        await Page.ConnectYouTubeCommand.ExecuteAsync(null);
        Assert.NotNull(Page.ConnectError);

        Page.Authorize = _ => Task.FromResult("token");
        await Page.ConnectYouTubeCommand.ExecuteAsync(null);
        Assert.Equal("連携済み", Page.YouTubeStatusText);

        var signedOut = false;
        Page.SignOut = () => signedOut = true;
        Page.DisconnectYouTubeCommand.Execute(null);
        Assert.True(signedOut);
        Assert.True(Page.CanConnectYouTube);
    }

    // ---- キャラ名・その他 ----

    [Fact]
    public void Default_my_fighter_can_be_set_and_cleared()
    {
        Assert.Contains("プリン", Page.FighterOptions);

        Page.DefaultMyFighter = "プリン";
        Assert.Equal("プリン", _settings.DefaultMyFighter);

        Page.DefaultMyFighter = Page.FighterOptions[0];
        Assert.Null(_settings.DefaultMyFighter);
    }

    [Fact]
    public async Task Temp_files_cannot_be_cleaned_while_a_job_runs()
    {
        Page.CleanTempFiles = () => 3 * 1024 * 1024;
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var job = _host.Jobs.Enqueue(JobKind.Render, "ショート書き出し", "マリオ戦", ["out.mp4"], async _ =>
        {
            started.SetResult();
            await release.Task;
            return null;
        });
        await started.Task.WaitAsync(Timeout);
        Assert.False(Page.CleanTempCommand.CanExecute(null));

        release.SetResult();
        await job.Completion.WaitAsync(Timeout);
        Page.CleanTempCommand.Execute(null);

        Assert.EndsWith("を消しました。", Page.CleanTempResult);
    }

    [Fact]
    public async Task Remembered_thumbnails_are_shown_and_can_be_cleared()
    {
        // TC-25d（SCR-19-I09）
        var thumbs = new ThumbnailCache();
        Page.Thumbnails = thumbs;
        Page.OnShown();
        Assert.False(Page.ClearThumbnailsCommand.CanExecute(null));
        Assert.Equal("覚えているサムネイルはありません。", Page.ThumbnailCacheText);

        var image = Path.Combine(_dir, "thumb.png");
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(
            320, 180, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[320 * 180 * 4], 320 * 4)));
        using (var stream = File.Create(image))
        {
            encoder.Save(stream);
        }

        await thumbs.LoadAsync(image, 240);
        Page.OnShown();
        Assert.Contains("いま 1 枚", Page.ThumbnailCacheText);
        Assert.True(Page.ClearThumbnailsCommand.CanExecute(null));

        Page.ClearThumbnailsCommand.Execute(null);

        Assert.Equal(0, thumbs.Count);
        Assert.StartsWith("消しました。", Page.ClearThumbnailsResult);
        Assert.False(Page.ClearThumbnailsCommand.CanExecute(null));
        Assert.True(File.Exists(image)); // ファイルは消さない
    }

    [Fact]
    public async Task Rebuild_asks_then_rebuilds_from_the_save_root()
    {
        var cut = Path.Combine(_dir, SavePathRule.CutFolderName, "2026", "10", "10");
        Directory.CreateDirectory(cut);
        File.WriteAllBytes(Path.Combine(cut, "2026-10-10 17-17-41_001_16358470_W.mp4"), []);
        _settings.SaveRoot = _dir;
        var finished = new TaskCompletionSource<Job>();
        _host.Jobs.JobFinished += (_, job) => finished.TrySetResult(job);

        var canceling = Page.RebuildCommand.ExecuteAsync(null);
        Page.AnswerPromptCommand.Execute(null);
        await canceling.WaitAsync(Timeout);
        Assert.Empty(_host.Jobs.Active);

        var rebuilding = Page.RebuildCommand.ExecuteAsync(null);
        Page.AnswerPromptCommand.Execute("rebuild");
        await rebuilding.WaitAsync(Timeout);
        var job = await finished.Task.WaitAsync(Timeout);

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(1, _host.Matches!.Count());
        Assert.Single(Directory.GetFiles(_dir, "library.db.bak-rebuild-*"));
    }
}
