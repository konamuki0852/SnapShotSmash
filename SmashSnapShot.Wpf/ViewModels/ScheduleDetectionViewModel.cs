using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// 自動分割用の検出（SCR-19-I11。「手動と同じものを使う」をオフにしたとき）。手動の検出（SCR-19-I01・I02）と
/// 同じ名前の項目を持ち、画面は同じ部品（検出の編集）で表示する。値は <see cref="ScheduleSettings"/> に書き、手動の値は変えない。
/// </summary>
public sealed partial class ScheduleDetectionViewModel : ObservableObject
{
    private readonly ScheduleSettings _schedule;
    private readonly Action _save;

    public ScheduleDetectionViewModel(ScheduleSettings schedule, Action save)
    {
        _schedule = schedule;
        _save = save;
        profile = schedule.Profile;
    }

    /// <summary>自動分割用の検出プロファイル。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    private DetectionProfile profile;

    partial void OnProfileChanged(DetectionProfile value)
    {
        _schedule.Profile = value;
        DetectionError = null;
        _save();
        NotifyDetection();
    }

    /// <summary>詳細パラメータを編集できる（カスタムのときだけ）。</summary>
    public bool IsCustom => Profile == DetectionProfile.Custom;

    /// <summary>無音と暗転を両方オフにしようとしたときの案内。</summary>
    [ObservableProperty]
    private string? detectionError;

    private DetectionParameters Shown => _schedule.OwnDetection;

    public bool SilenceEnabled
    {
        get => Shown.SilenceEnabled;
        set => UpdateCustom(p => p with { SilenceEnabled = value });
    }

    public double SilenceThresholdDb
    {
        get => Shown.SilenceThresholdDb;
        set => UpdateCustom(p => p with { SilenceThresholdDb = (int)Math.Round(value) });
    }

    public double SilenceHoldMs
    {
        get => Shown.SilenceHoldMs;
        set => UpdateCustom(p => p with { SilenceHoldMs = (int)Math.Round(value) });
    }

    public bool BlackEnabled
    {
        get => Shown.BlackEnabled;
        set => UpdateCustom(p => p with { BlackEnabled = value });
    }

    public double BlackScanSeconds
    {
        get => Shown.BlackScanSeconds;
        set => UpdateCustom(p => p with { BlackScanSeconds = (int)Math.Round(value) });
    }

    public double BlackHoldMs
    {
        get => Shown.BlackHoldMs;
        set => UpdateCustom(p => p with { BlackHoldMs = (int)Math.Round(value) });
    }

    /// <summary>試合とみなす長さ（秒。自動分割用のどのプロファイルでも使う）。</summary>
    public double BattleMinSeconds
    {
        get => _schedule.BattleMinSeconds;
        set
        {
            var seconds = (int)Math.Round(value);
            if (seconds == _schedule.BattleMinSeconds)
            {
                return;
            }

            _schedule.BattleMinSeconds = seconds;
            _save();
            OnPropertyChanged();
        }
    }

    /// <summary>「既定に戻す」: 自動分割用の詳細パラメータと試合とみなす長さを標準の値に戻す。</summary>
    [RelayCommand]
    private void ResetDetection()
    {
        _schedule.CustomDetection = DetectionProfiles.Defaults;
        DetectionError = null;
        _save();
        NotifyDetection();
    }

    private void UpdateCustom(Func<DetectionParameters, DetectionParameters> change)
    {
        if (!IsCustom)
        {
            NotifyDetection();
            return;
        }

        var next = change(_schedule.CustomDetection);
        if (!next.SilenceEnabled && !next.BlackEnabled)
        {
            DetectionError = "無音と暗転の少なくとも一方はオンにしてください。";
            NotifyDetection();
            return;
        }

        DetectionError = null;
        if (next == _schedule.CustomDetection)
        {
            return;
        }

        _schedule.CustomDetection = next;
        _save();
        NotifyDetection();
    }

    private void NotifyDetection()
    {
        foreach (var name in (string[])[nameof(SilenceEnabled), nameof(SilenceThresholdDb), nameof(SilenceHoldMs), nameof(BlackEnabled),
                     nameof(BlackScanSeconds), nameof(BlackHoldMs), nameof(BattleMinSeconds)])
        {
            OnPropertyChanged(name);
        }
    }
}
