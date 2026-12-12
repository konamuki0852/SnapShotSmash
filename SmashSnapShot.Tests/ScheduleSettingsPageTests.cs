using System.IO;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>
/// 設定（SCR-19）の「スケジュール（自動分割）」の検証（TC-26h）。予約は偽物に差し替え、本物のタスク スケジューラには触れない。
/// </summary>
public sealed class ScheduleSettingsPageTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private readonly AppSettings _settings = new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private readonly FakeTasks _tasks = new();
    private readonly string _recordings;

    public ScheduleSettingsPageTests()
    {
        _recordings = Path.Combine(_dir, "rec");
        Directory.CreateDirectory(_recordings);
        _settings.SaveRoot = Path.Combine(_dir, "root");
        _host = AppHost.Start(_settings, () => { }, Path.Combine(_dir, "library.db"), uiContext: null);
        _shell = new ShellViewModel(_host, () => Task.FromResult(true));
        Page.ScheduledTasks = _tasks;
        Page.ReadScheduleStatus = () => null;
        Page.IsScheduleRunning = () => false;
        Page.Now = () => new DateTime(2026, 12, 6, 12, 0, 0);
        Page.PickFolder = (_, _) => _recordings;
    }

    public void Dispose()
    {
        _host.Jobs.ShutdownAsync(Timeout).GetAwaiter().GetResult();
        _host.Dispose();
        TestFolders.Delete(_dir);
    }

    private SettingsPageViewModel Page => _shell.SettingsPage;

    [Fact]
    public async Task Turning_on_registers_and_turning_off_unregisters()
    {
        Page.ChooseScheduleFolderCommand.Execute(null);
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;

        Assert.True(_settings.Schedule.Enabled);
        Assert.Equal(["register 03:00"], _tasks.Calls);
        Assert.Equal("次の分割: 12/7 3:00（その時刻に PC が止まっていたら、次に使えるようになったとき）", Page.NextScheduleText);
        Assert.True(Page.RunScheduleNowCommand.CanExecute(null));

        Page.ScheduleEnabled = false;
        await Page.ScheduleTask;

        Assert.False(_settings.Schedule.Enabled);
        Assert.Equal(["register 03:00", "unregister"], _tasks.Calls);
        Assert.Equal("オフのあいだは分割しません。", Page.NextScheduleText);
        Assert.False(Page.RunScheduleNowCommand.CanExecute(null));
    }

    [Fact]
    public async Task Turning_on_without_a_folder_asks_for_one()
    {
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;

        Assert.Equal(_recordings, _settings.Schedule.SourceFolder);
        Assert.True(_settings.Schedule.Enabled);

        // フォルダを選ばなければオンにならない
        var page2 = new ScheduleSettingsPageTests();
        try
        {
            page2.Page.PickFolder = (_, _) => null;
            page2.Page.ScheduleEnabled = true;
            await page2.Page.ScheduleTask;
            Assert.False(page2._settings.Schedule.Enabled);
            Assert.Empty(page2._tasks.Calls);
            Assert.NotNull(page2.Page.ScheduleError);
        }
        finally
        {
            page2.Dispose();
        }
    }

    [Fact]
    public async Task Changing_time_reregisters_only_when_on()
    {
        Page.ScheduleHour = 5;
        Page.ScheduleMinute = 7;
        Assert.Equal("05:07", _settings.Schedule.Time);
        Assert.Empty(_tasks.Calls);

        Page.ChooseScheduleFolderCommand.Execute(null);
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;
        Page.ScheduleHour = 22;
        await Page.ScheduleTask;

        Assert.Equal(["register 05:07", "register 22:07"], _tasks.Calls);
        Assert.Contains("22:07", Page.NextScheduleText);
    }

    [Fact]
    public async Task Changing_folder_does_not_touch_the_task()
    {
        Page.ChooseScheduleFolderCommand.Execute(null);
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;
        var other = Path.Combine(_dir, "other");
        Page.PickFolder = (_, _) => other;

        Page.ChooseScheduleFolderCommand.Execute(null);

        Assert.Equal(other, _settings.Schedule.SourceFolder);
        Assert.Equal(other, Page.ScheduleFolderText);
        Assert.Single(_tasks.Calls);
    }

    [Fact]
    public void Folders_inside_the_outputs_are_refused()
    {
        Page.PickFolder = (_, _) => Path.Combine(_settings.SaveRoot!, SavePathRule.CutFolderName);

        Page.ChooseScheduleFolderCommand.Execute(null);

        Assert.Null(_settings.Schedule.SourceFolder);
        Assert.Contains("カット", Page.ScheduleError);
    }

    [Fact]
    public async Task Failed_registration_turns_it_back_off_with_err15()
    {
        _tasks.Fail = true;
        Page.ChooseScheduleFolderCommand.Execute(null);

        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;

        Assert.False(_settings.Schedule.Enabled);
        Assert.False(Page.ScheduleEnabled);
        Assert.Equal(SettingsPageViewModel.ScheduleRegisterError, Page.ScheduleError);
    }

    [Fact]
    public async Task Failed_reregistration_keeps_the_previous_time()
    {
        Page.ChooseScheduleFolderCommand.Execute(null);
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;
        _tasks.Fail = true;

        Page.ScheduleHour = 6;
        await Page.ScheduleTask;

        Assert.Equal("03:00", _settings.Schedule.Time);
        Assert.Equal(3, Page.ScheduleHour);
        Assert.NotNull(Page.ScheduleError);
    }

    [Fact]
    public async Task Run_now_starts_the_task_and_shows_running()
    {
        Page.ChooseScheduleFolderCommand.Execute(null);
        Page.ScheduleEnabled = true;
        await Page.ScheduleTask;

        await Page.RunScheduleNowCommand.ExecuteAsync(null);

        Assert.Equal("run", _tasks.Calls[^1]);
        Assert.StartsWith("分割しています", Page.ScheduleStatusText);
        Assert.False(Page.RunScheduleNowCommand.CanExecute(null));
    }

    [Fact]
    public void Own_detection_is_used_only_when_manual_is_off_and_does_not_change_manual()
    {
        Assert.True(Page.UseManualDetectionForSchedule);

        Page.UseManualDetectionForSchedule = false;
        Page.ScheduleDetection.Profile = DetectionProfile.Custom;
        Page.ScheduleDetection.SilenceThresholdDb = -55;
        Page.ScheduleDetection.SilenceEnabled = false;
        Page.ScheduleDetection.BlackEnabled = false;

        Assert.False(_settings.Schedule.UseManualDetection);
        Assert.Equal(-55, _settings.ScheduleDetection.SilenceThresholdDb);
        Assert.True(_settings.ScheduleDetection.BlackEnabled);
        Assert.NotNull(Page.ScheduleDetection.DetectionError);
        Assert.Equal(DetectionProfile.Standard, _settings.Profile);
        Assert.Equal(DetectionProfiles.StandardSilenceThresholdDb, _settings.EffectiveDetection.SilenceThresholdDb);

        Page.ScheduleDetection.ResetDetectionCommand.Execute(null);
        Assert.Equal(DetectionProfiles.Defaults, _settings.Schedule.CustomDetection);
    }

    [Fact]
    public void Shown_page_reads_the_last_result()
    {
        Page.ReadScheduleStatus = () => new ScheduleStatus
        {
            StartedAt = new DateTime(2026, 12, 6, 3, 0, 0),
            FinishedAt = new DateTime(2026, 12, 6, 3, 20, 0),
            Items = [new("a.mp4", ScheduleStatusItem.Split, 4)],
        };

        Page.OnShown();

        Assert.Contains("録画 1 本を分割し 4 試合を保存", Page.ScheduleStatusText);
    }

    [Fact]
    public void Clean_temp_is_blocked_while_scheduled_split_runs()
    {
        Assert.True(Page.CanCleanTemp);

        Page.IsScheduleRunning = () => true;
        Page.OnShown();

        Assert.False(Page.CanCleanTemp);
        Assert.False(Page.CleanTempCommand.CanExecute(null));
        Assert.Contains("自動分割", Page.CleanTempHint);
    }

    [Fact]
    public void Import_page_shows_the_schedule()
    {
        Assert.Equal("自動分割: オフ", _shell.ImportPage.ScheduleText);

        _settings.Schedule.Enabled = true;
        _settings.Schedule.Time = "07:05";

        Assert.Equal("自動分割: 毎日 7:05", _shell.ImportPage.ScheduleText);
    }

    /// <summary>呼ばれた操作を記録する予約の偽物。</summary>
    private sealed class FakeTasks : IScheduledTaskService
    {
        public List<string> Calls { get; } = [];

        public bool Fail { get; set; }

        public Task RegisterAsync(TimeOnly time) => Record($"register {time:HH\\:mm}");

        public Task UnregisterAsync() => Record("unregister");

        public Task RunNowAsync() => Record("run");

        private Task Record(string call)
        {
            if (Fail)
            {
                throw new ScheduledTaskException("テストの失敗");
            }

            Calls.Add(call);
            return Task.CompletedTask;
        }
    }
}
