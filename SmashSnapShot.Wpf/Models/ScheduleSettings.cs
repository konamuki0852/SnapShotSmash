using System.Globalization;
using System.Text.Json.Serialization;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 録画の自動分割の予約と、自動分割用の検出（ENT-01 の <c>Schedule</c>・FN-31）。
/// 検出の値は手動（ENT-01 直下）とは別に持ち、「手動と同じものを使う」（既定オン）のときは使わない。
/// </summary>
public sealed class ScheduleSettings
{
    /// <summary>時刻が読めないときに使う時刻。</summary>
    public static readonly TimeOnly DefaultTime = new(3, 0);

    /// <summary>毎日決まった時刻に録画を分割するか（SCR-19-I10）。</summary>
    public bool Enabled { get; set; }

    /// <summary>時刻（<c>HH:mm</c>）。</summary>
    public string Time { get; set; } = Format(DefaultTime);

    /// <summary>録画のフォルダ（直下の録画が対象）。未設定は null。</summary>
    public string? SourceFolder { get; set; }

    /// <summary>手動と同じ検出を使うか（SCR-19-I11。既定オン）。</summary>
    public bool UseManualDetection { get; set; } = true;

    /// <summary>自動分割用の検出プロファイルのトークン（ENT-01 の DetectionProfile と同じ）。</summary>
    [JsonPropertyName("DetectionProfile")]
    public string DetectionProfileToken { get; set; } = DetectionProfiles.ToToken(DetectionProfile.Standard);

    public bool SilenceEnabled { get; set; } = DetectionProfiles.Defaults.SilenceEnabled;

    public int SilenceThresholdDb { get; set; } = DetectionProfiles.Defaults.SilenceThresholdDb;

    public int SilenceHoldMs { get; set; } = DetectionProfiles.Defaults.SilenceHoldMs;

    public bool BlackEnabled { get; set; } = DetectionProfiles.Defaults.BlackEnabled;

    public int BlackScanSeconds { get; set; } = DetectionProfiles.Defaults.BlackScanSeconds;

    public int BlackHoldMs { get; set; } = DetectionProfiles.Defaults.BlackHoldMs;

    public int BattleMinSeconds { get; set; } = DetectionProfiles.Defaults.BattleMinSeconds;

    /// <summary>自動分割用の検出プロファイル（読めないトークンは標準）。</summary>
    [JsonIgnore]
    public DetectionProfile Profile
    {
        get => DetectionProfiles.FromToken(DetectionProfileToken) ?? DetectionProfile.Standard;
        set => DetectionProfileToken = DetectionProfiles.ToToken(value);
    }

    /// <summary>自動分割用のカスタムの値（上の各値をまとめたもの）。</summary>
    [JsonIgnore]
    public DetectionParameters CustomDetection
    {
        get => new(SilenceEnabled, SilenceThresholdDb, SilenceHoldMs, BlackEnabled, BlackScanSeconds, BlackHoldMs, BattleMinSeconds);
        set
        {
            SilenceEnabled = value.SilenceEnabled;
            SilenceThresholdDb = value.SilenceThresholdDb;
            SilenceHoldMs = value.SilenceHoldMs;
            BlackEnabled = value.BlackEnabled;
            BlackScanSeconds = value.BlackScanSeconds;
            BlackHoldMs = value.BlackHoldMs;
            BattleMinSeconds = value.BattleMinSeconds;
        }
    }

    /// <summary>自動分割用のプロファイルとカスタムの値から決まる検出の値（「手動と同じものを使う」がオフのとき）。</summary>
    [JsonIgnore]
    public DetectionParameters OwnDetection => DetectionProfiles.Resolve(Profile, CustomDetection);

    /// <summary>時刻（読めなければ 3:00）。</summary>
    [JsonIgnore]
    public TimeOnly TimeOfDay
    {
        get => ParseTime(Time);
        set => Time = Format(value);
    }

    /// <summary>
    /// <c>H:m</c>・<c>HH:mm</c> を時刻として読む（PRC-24）。0:00〜23:59 以外・読めない値は 3:00。
    /// </summary>
    public static TimeOnly ParseTime(string? text)
    {
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hour)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minute)
            && hour is >= 0 and <= 23 && minute is >= 0 and <= 59)
        {
            return new TimeOnly(hour, minute);
        }

        return DefaultTime;
    }

    /// <summary>時刻を <c>HH:mm</c> にする。</summary>
    public static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
