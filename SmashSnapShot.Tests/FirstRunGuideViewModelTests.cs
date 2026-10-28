using System.IO;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>初回ガイド（SCR-21）の検証: 出す条件・手順の進み方・あとで設定する（TC-21d）。</summary>
public sealed class FirstRunGuideViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private bool _ffmpeg;
    private AppHost? _host;

    public FirstRunGuideViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        _host?.Dispose();
        TestFolders.Delete(_dir);
    }

    private ShellViewModel Create()
    {
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
        return new ShellViewModel(_host, () => Task.FromResult(_ffmpeg));
    }

    [Fact]
    public async Task Opens_at_startup_only_when_setup_is_missing()
    {
        _ffmpeg = true;
        _settings.SaveRoot = _dir;
        var ready = Create();
        await ready.InitializeAsync();
        Assert.Null(ready.FirstRunGuide);

        _host!.Dispose();
        _settings.SaveRoot = null;
        var shell = Create();
        await shell.InitializeAsync();

        Assert.Equal(FirstRunStep.SaveRoot, shell.FirstRunGuide?.CurrentStep);
    }

    [Fact]
    public async Task Steps_advance_only_after_each_is_done()
    {
        var shell = Create();
        await shell.InitializeAsync();
        var guide = shell.FirstRunGuide!;
        Assert.Equal(FirstRunStep.FFmpeg, guide.CurrentStep);
        Assert.False(guide.NextCommand.CanExecute(null));

        await guide.RecheckFFmpegCommand.ExecuteAsync(null);
        Assert.StartsWith("見つかりませんでした（", guide.FFmpegNotFoundText); // 確かめたことが分かる

        _ffmpeg = true;
        await guide.RecheckFFmpegCommand.ExecuteAsync(null);
        Assert.Null(guide.FFmpegNotFoundText);
        Assert.True(guide.NextCommand.CanExecute(null));
        await guide.NextCommand.ExecuteAsync(null);
        Assert.Equal(FirstRunStep.SaveRoot, guide.CurrentStep);
        Assert.False(guide.NextCommand.CanExecute(null));
        Assert.Equal((true, false), (guide.ShowChooseSaveRoot, guide.ShowRechooseSaveRoot));

        var file = Path.Combine(_dir, "ファイル");
        File.WriteAllText(file, "");
        guide.PickFolder = _ => file;
        guide.ChooseSaveRootCommand.Execute(null);
        Assert.NotNull(guide.SaveRootError);
        Assert.False(guide.IsSaveRootDone);

        guide.PickFolder = _ => Path.Combine(_dir, "保存先");
        guide.ChooseSaveRootCommand.Execute(null);
        Assert.Equal((false, true), (guide.ShowChooseSaveRoot, guide.ShowRechooseSaveRoot)); // 決めた後は控えめな「選び直す…」
        await guide.NextCommand.ExecuteAsync(null);
        Assert.Equal((FirstRunStep.TryImport, "取り込み画面へ"), (guide.CurrentStep, guide.NextLabel));

        shell.NavigateCommand.Execute(ShellPage.Library);
        await guide.NextCommand.ExecuteAsync(null);
        Assert.Null(shell.FirstRunGuide);
        Assert.Equal(ShellPage.Import, shell.CurrentPage);
        Assert.False(shell.NeedsSetup);
    }

    [Fact]
    public async Task Later_closes_and_a_setup_request_reopens_it()
    {
        var shell = Create();
        await shell.InitializeAsync();

        shell.FirstRunGuide!.LaterCommand.Execute(null);
        Assert.Null(shell.FirstRunGuide);

        shell.RequestSetup();
        Assert.NotNull(shell.FirstRunGuide);
        shell.CloseOverlaysCommand.Execute(null);
        Assert.Null(shell.FirstRunGuide);
    }

    [Fact]
    public async Task Suggests_the_v1_save_folder()
    {
        _ffmpeg = true;
        var old = Directory.CreateDirectory(Path.Combine(_dir, "リプレイ")).FullName;
        _settings.LastSaveFolder = old;
        var shell = Create();
        await shell.InitializeAsync();
        var guide = shell.FirstRunGuide!;

        Assert.Equal(old, guide.SaveRootSuggestion);
        guide.UseSuggestionCommand.Execute(null);

        Assert.Equal(old, _settings.SaveRoot);
        Assert.False(guide.ShowSuggestion);
    }

    [Fact]
    public async Task Setup_request_shows_the_db_error_when_setup_is_done()
    {
        File.WriteAllText(Path.Combine(_dir, "library.db"), "これは SQLite のファイルではない");
        _ffmpeg = true;
        _settings.SaveRoot = _dir;
        var shell = Create();
        await shell.InitializeAsync();

        shell.RequestSetup();

        Assert.Null(shell.FirstRunGuide);
        Assert.True(shell.Toast?.IsError);
    }
}
