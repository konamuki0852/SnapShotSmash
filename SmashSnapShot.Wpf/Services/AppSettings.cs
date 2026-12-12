using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Models.YouTube;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// ユーザー設定（%APPDATA%\SmashSnapShot\settings.json・ENT-01）。秘匿情報は含まない。
/// </summary>
public class AppSettings
{
    public string? LastOpenFolder { get; set; }
    public string? LastBgmFolder { get; set; }
    public string? LastShortPresetFolder { get; set; }

    /// <summary>（v1.x）直近の保存先。v2.0 は書き込まず、初回ガイドの保存ルートの候補にだけ使う。</summary>
    public string? LastSaveFolder { get; set; }

    /// <summary>保存ルート。配下に カット\{年}\{月}\{日}・ショート\{年}\{月}\{日} を作る（REQ-21）。未設定は null。</summary>
    public string? SaveRoot { get; set; }

    /// <summary>保存のたびに保存先を確認するか（既定はしない）。</summary>
    public bool AskSaveFolderEveryTime { get; set; }

    /// <summary>試合ファイル名の規則（<see cref="FileNameBuilder"/>）。</summary>
    public string FileNamePattern { get; set; } = FileNameBuilder.DefaultPattern;

    /// <summary>検出プロファイルのトークン（standard / silence_only / black_only / custom）。v1.x の設定では null。</summary>
    [JsonPropertyName("DetectionProfile")]
    public string? DetectionProfileToken { get; set; }

    /// <summary>自分キャラを判定できないときに使う既定（正式名）。</summary>
    public string? DefaultMyFighter { get; set; }

    /// <summary>投稿の下書きテンプレートと公開範囲の既定。</summary>
    public YouTubeTemplateSettings YouTube { get; set; } = new();

    /// <summary>ジョブの完了を通知するか（失敗は常に通知）。</summary>
    public bool NotifyOnJobComplete { get; set; } = true;

    /// <summary>無音検出を有効にするか。無音・暗転の少なくとも一方が有効でないとカット処理は開始できない。</summary>
    public bool SilenceEnabled { get; set; } = true;

    /// <summary>暗転（映像）検出を有効にするか。無音と併用時は試合シーン冒頭のみ、暗転のみ有効時は全尺を走査する。</summary>
    public bool BlackEnabled { get; set; } = true;

    /// <summary>切れ目検出（silencedetect）の無音しきい値（dB）。UI で調整した値を記憶する。</summary>
    public int SilenceThresholdDb { get; set; } = VideoDetectorService.DefaultSilenceNoiseDb;

    /// <summary>切れ目とみなす無音の継続下限（ミリ秒）。処理時は動画のフレーム数へ切り上げて適用。UI で調整した値を記憶する。</summary>
    public int SilenceHoldMs { get; set; } = VideoDetectorService.DefaultSilenceHoldMs;

    /// <summary>この秒数を超えるシーンを「対戦」として自動選択する下限（秒）。UI で調整した値を記憶する。</summary>
    public int BattleMinSeconds { get; set; } = DetectionProfiles.StandardBattleMinSeconds;

    /// <summary>試合シーン冒頭を暗転（映像）で全数走査する秒数。無音で拾えない短い暗転の補助検出用。0 で無効。UI で調整した値を記憶する。</summary>
    public int BlackScanSeconds { get; set; } = VideoDetectorService.DefaultBlackScanSeconds;

    /// <summary>暗転とみなす最小継続（ミリ秒）。blackdetect の d= に秒換算して渡す。UI で調整した値を記憶する。</summary>
    public int BlackHoldMs { get; set; } = VideoDetectorService.DefaultBlackHoldMs;

    /// <summary>カスタムプロファイルの検出パラメータ（上の各値をまとめたもの）。</summary>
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

    /// <summary>
    /// 使う検出プロファイル。v1.x の設定（未設定）なら、検出の値が標準と同じなら標準、違えばカスタムにする（PRC-21）。
    /// </summary>
    [JsonIgnore]
    public DetectionProfile Profile
    {
        get => DetectionProfiles.FromToken(DetectionProfileToken) ?? DetectionProfiles.FromLegacySettings(CustomDetection);
        set => DetectionProfileToken = DetectionProfiles.ToToken(value);
    }

    /// <summary>解析に使う検出パラメータ（プロファイルを反映したもの）。</summary>
    [JsonIgnore]
    public DetectionParameters EffectiveDetection => DetectionProfiles.Resolve(Profile, CustomDetection);

    /// <summary>録画の自動分割の予約と自動分割用の検出（FN-31）。</summary>
    public ScheduleSettings Schedule { get; set; } = new();

    /// <summary>自動分割に使う検出パラメータ（「手動と同じものを使う」なら手動の値、そうでなければ自動分割用の値）。</summary>
    [JsonIgnore]
    public DetectionParameters ScheduleDetection =>
        (Schedule ?? new ScheduleSettings()).UseManualDetection ? EffectiveDetection : (Schedule ?? new ScheduleSettings()).OwnDetection;

    /// <summary>ショート編集の保持パラメータ（時間トリミングを除く）</summary>
    public ShortFormSettings ShortForm { get; set; } = new();

    /// <summary>ウィンドウごとの位置・サイズ記憶（キー: "Shell"。v1.x の "Main" などは読まずに残る）</summary>
    public Dictionary<string, WindowPlacement>? WindowPlacements { get; set; }

    public WindowPlacement? GetWindowPlacement(string key) =>
        WindowPlacements is not null && WindowPlacements.TryGetValue(key, out var p) ? p : null;

    public void SetWindowPlacement(string key, WindowPlacement placement)
    {
        WindowPlacements ??= new();
        WindowPlacements[key] = placement;
    }

    /// <summary>
    /// キャラ名マップのユーザー変更（既定との差分）。
    /// キー=認識文字(正規化前でも可) / 値=日本語名。値が空文字なら既定項目の削除を表す。
    /// </summary>
    public Dictionary<string, string>? FighterNameOverrides { get; set; }

    /// <summary>（v1.x）作成した動画の登録（ENT-06）。v2.0 は書き込まず消しもしない（試合 DB への取り込みと再構築の元）。</summary>
    public List<ManagedFileEntry> ManagedFiles { get; set; } = [];

    private static AppSettings? _instance;
    public static AppSettings Instance => _instance ??= Load();

    private static string SettingsPath => Path.Combine(AppPaths.AppDataDir, "settings.json");

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch
        {
            // 設定が壊れていても既定値で起動する
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 保存失敗は致命的でないため無視
        }
    }

    /// <summary>存在するフォルダのみ返す（削除済みフォルダを初期位置にしない）</summary>
    public static string? ExistingOrNull(string? folder) =>
        !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;

}
