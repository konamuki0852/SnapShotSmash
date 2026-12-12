using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>設定（SCR-19）の「スケジュール（自動分割）」節（I10〜I12・FN-31）。</summary>
public sealed partial class SettingsPageViewModel
{
    /// <summary>予約を作れないときの案内（ERR-15）。</summary>
    internal const string ScheduleRegisterError =
        "自動分割の予約を作れませんでした。もう一度オンにしてください。直らない場合は Windows の「タスク スケジューラ」が動いているか確認してください。";

    private ScheduleDetectionViewModel? _scheduleDetection;

    // ---- テストで差し替える処理 ----

    /// <summary>自動分割の予約（Windows タスク スケジューラ）。テストでは偽物にする。</summary>
    internal IScheduledTaskService ScheduledTasks { get; set; } = new ScheduledTaskService();

    /// <summary>前回の自動分割の結果を読む。</summary>
    internal Func<ScheduleStatus?> ReadScheduleStatus { get; set; } = () => ScheduleStatusFile.Read(ScheduleStatusFile.DefaultPath);

    /// <summary>自動分割が今動いているか。</summary>
    internal Func<bool> IsScheduleRunning { get; set; } = ScheduledSplitMode.IsRunning;

    /// <summary>今の日時（次の分割の表示に使う）。</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>最後に始めた予約の登録・削除（テストで終わりを待つ）。</summary>
    internal Task ScheduleTask { get; private set; } = Task.CompletedTask;

    private ScheduleSettings Schedule => Settings.Schedule ??= new ScheduleSettings();

    // ---- 実行の予約（I10） ----

    /// <summary>毎日決まった時刻に録画を分割する。オンで予約を作り、オフで消す。</summary>
    public bool ScheduleEnabled
    {
        get => Schedule.Enabled;
        set
        {
            if (value != Schedule.Enabled)
            {
                ScheduleTask = SetScheduleEnabledAsync(value);
            }
        }
    }

    /// <summary>時の選択肢（0〜23）。</summary>
    public IReadOnlyList<int> ScheduleHours { get; } = [.. Enumerable.Range(0, 24)];

    /// <summary>分の選択肢（0〜59）。</summary>
    public IReadOnlyList<int> ScheduleMinutes { get; } = [.. Enumerable.Range(0, 60)];

    public int ScheduleHour
    {
        get => Schedule.TimeOfDay.Hour;
        set => ChangeScheduleTime(new TimeOnly(Math.Clamp(value, 0, 23), Schedule.TimeOfDay.Minute));
    }

    public int ScheduleMinute
    {
        get => Schedule.TimeOfDay.Minute;
        set => ChangeScheduleTime(new TimeOnly(Schedule.TimeOfDay.Hour, Math.Clamp(value, 0, 59)));
    }

    /// <summary>録画のフォルダ。</summary>
    public string ScheduleFolderText => string.IsNullOrWhiteSpace(Schedule.SourceFolder) ? "まだ決めていません" : Schedule.SourceFolder!;

    /// <summary>次に分割する日時（オフなら分割しないこと）。</summary>
    public string NextScheduleText
    {
        get
        {
            if (!Schedule.Enabled)
            {
                return "オフのあいだは分割しません。";
            }

            var now = Now();
            var next = DateOnly.FromDateTime(now).ToDateTime(Schedule.TimeOfDay);
            if (next <= now)
            {
                next = next.AddDays(1);
            }

            return $"次の分割: {next.ToString("M/d H:mm", CultureInfo.InvariantCulture)}（その時刻に PC が止まっていたら、次に使えるようになったとき）";
        }
    }

    /// <summary>予約を作れない・フォルダを選べないときの案内（ERR-15 など）。</summary>
    [ObservableProperty]
    private string? scheduleError;

    /// <summary>予約を登録・削除している途中。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleSchedule))]
    [NotifyCanExecuteChangedFor(nameof(RunScheduleNowCommand))]
    private bool isScheduleBusy;

    /// <summary>オン・オフを切り替えられる（登録・削除の途中は切り替えない）。</summary>
    public bool CanToggleSchedule => !IsScheduleBusy;

    /// <summary>「フォルダを選ぶ…」: 録画のフォルダを選ぶ（保存先のカット・ショートの中は選べない）。</summary>
    [RelayCommand]
    private void ChooseScheduleFolder() => PickScheduleFolder();

    private bool PickScheduleFolder()
    {
        var initial = AppSettings.ExistingOrNull(Schedule.SourceFolder) ?? AppSettings.ExistingOrNull(Settings.LastOpenFolder);
        if (PickFolder("自動で分割する録画のフォルダを選ぶ", initial) is not { } folder)
        {
            return false;
        }

        if (ScheduledSplitTargets.IsInsideOutputs(folder, Settings.SaveRoot))
        {
            ScheduleError = "保存先の「カット」「ショート」の中は選べません。録画ソフトが録画を保存するフォルダを選んでください。";
            return false;
        }

        Schedule.SourceFolder = folder;
        ScheduleError = null;
        Save();
        OnPropertyChanged(nameof(ScheduleFolderText));
        return true;
    }

    private async Task SetScheduleEnabledAsync(bool enabled)
    {
        if (enabled && string.IsNullOrWhiteSpace(Schedule.SourceFolder) && !PickScheduleFolder())
        {
            ScheduleError ??= "録画のフォルダを選ぶとオンにできます。";
            OnPropertyChanged(nameof(ScheduleEnabled));
            return;
        }

        IsScheduleBusy = true;
        Schedule.Enabled = enabled;
        OnPropertyChanged(nameof(ScheduleEnabled));
        try
        {
            if (enabled)
            {
                await ScheduledTasks.RegisterAsync(Schedule.TimeOfDay);
            }
            else
            {
                await ScheduledTasks.UnregisterAsync();
            }

            ScheduleError = null;
        }
        catch (ScheduledTaskException ex)
        {
            AppLog.Error("Schedule.Register", ex);
            if (enabled)
            {
                Schedule.Enabled = false; // 作れなかったらオフに戻す（消せなかったときはオフのまま。自動分割はオフなら何もしない）
            }

            ScheduleError = enabled ? ScheduleRegisterError : "自動分割の予約を消せませんでした。Windows の「タスク スケジューラ」で SmashSnapShot-ScheduledSplit を消してください。";
        }
        finally
        {
            IsScheduleBusy = false;
            Save();
            NotifySchedule();
        }
    }

    private void ChangeScheduleTime(TimeOnly time)
    {
        var previous = Schedule.TimeOfDay;
        if (time == previous)
        {
            return;
        }

        Schedule.TimeOfDay = time;
        Save();
        NotifySchedule();
        if (Schedule.Enabled)
        {
            ScheduleTask = ReregisterAsync(previous);
        }
    }

    private async Task ReregisterAsync(TimeOnly previous)
    {
        IsScheduleBusy = true;
        try
        {
            await ScheduledTasks.RegisterAsync(Schedule.TimeOfDay);
            ScheduleError = null;
        }
        catch (ScheduledTaskException ex)
        {
            AppLog.Error("Schedule.Register", ex);
            Schedule.TimeOfDay = previous; // 予約は前の時刻のまま
            ScheduleError = ScheduleRegisterError;
            Save();
        }
        finally
        {
            IsScheduleBusy = false;
            NotifySchedule();
        }
    }

    // ---- 検出（I11） ----

    /// <summary>「手動と同じものを使う」（既定オン）。オフにすると自動分割用の検出を選べる。</summary>
    public bool UseManualDetectionForSchedule
    {
        get => Schedule.UseManualDetection;
        set
        {
            if (value == Schedule.UseManualDetection)
            {
                return;
            }

            Schedule.UseManualDetection = value;
            Save();
            OnPropertyChanged();
        }
    }

    /// <summary>自動分割用の検出（「手動と同じものを使う」がオフのときに表示）。</summary>
    public ScheduleDetectionViewModel ScheduleDetection => _scheduleDetection ??= new ScheduleDetectionViewModel(Schedule, Save);

    // ---- 前回の結果と今すぐ（I12） ----

    /// <summary>前回の結果（無ければ「まだ分割していません」）。</summary>
    [ObservableProperty]
    private string scheduleStatusText = "まだ分割していません。";

    /// <summary>自動分割が今動いている。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunScheduleNowCommand))]
    private bool isScheduleRunningNow;

    /// <summary>前回の結果を読み直す（ページを開いたとき・「結果を読み直す」）。</summary>
    [RelayCommand]
    private void RefreshScheduleStatus()
    {
        IsScheduleRunningNow = IsScheduleRunning();
        ScheduleStatusText = ScheduleStatusFile.Describe(ReadScheduleStatus(), IsScheduleRunningNow);
    }

    private bool CanRunScheduleNow() => Schedule.Enabled && !IsScheduleBusy && !IsScheduleRunningNow;

    /// <summary>「今すぐ分割する」: 予約を今すぐ動かす（時刻を待たずに、予約と同じ条件で分割する）。</summary>
    [RelayCommand(CanExecute = nameof(CanRunScheduleNow))]
    private async Task RunScheduleNowAsync()
    {
        try
        {
            await ScheduledTasks.RunNowAsync();
            IsScheduleRunningNow = true;
            ScheduleStatusText = "分割しています…（終わったら「結果を読み直す」で確かめられます）";
            ScheduleError = null;
        }
        catch (ScheduledTaskException ex)
        {
            AppLog.Error("Schedule.RunNow", ex);
            ScheduleError = ScheduleRegisterError;
        }
    }

    private void NotifySchedule()
    {
        foreach (var name in (string[])[nameof(ScheduleEnabled), nameof(ScheduleHour), nameof(ScheduleMinute), nameof(ScheduleFolderText),
                     nameof(NextScheduleText), nameof(UseManualDetectionForSchedule)])
        {
            OnPropertyChanged(name);
        }

        RunScheduleNowCommand.NotifyCanExecuteChanged();
    }

    private void OnShownSchedule()
    {
        NotifySchedule();
        RefreshScheduleStatus();
        OnPropertyChanged(nameof(CanCleanTemp));
        OnPropertyChanged(nameof(CleanTempHint));
        CleanTempCommand.NotifyCanExecuteChanged();
    }
}
