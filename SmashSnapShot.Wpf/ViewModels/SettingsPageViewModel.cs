using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>設定（SCR-19）の節。並びは画面の左の一覧の順。</summary>
public enum SettingsSection
{
    Detection,
    SaveAndNaming,
    Schedule,
    ShortDefaults,
    YouTube,
    Fighters,
    Other,
}

/// <summary>ファイル名の部品 1 つ（SCR-19-I04 のチップ）。</summary>
public sealed partial class FileNamePartViewModel(string token, bool isIncluded, Action changed) : ObservableObject
{
    public string Token { get; } = token;

    public string Label => FileNameParts.Label(Token);

    /// <summary>外せない部品（録画名・番号）。</summary>
    public bool IsRequired => FileNameParts.IsRequired(Token);

    [ObservableProperty]
    private bool isIncluded = isIncluded;

    partial void OnIsIncludedChanged(bool value) => changed();

    /// <summary>支援技術に読ませる名前。</summary>
    public override string ToString() => IsIncluded || IsRequired ? Label : $"{Label}（外しています）";
}

/// <summary>
/// 設定（SCR-19）の ViewModel。日常の画面から外した設定を目的別の節にまとめ、変えたらすぐ保存する。
/// </summary>
public sealed partial class SettingsPageViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;

    public SettingsPageViewModel(AppHost host, ShellViewModel shell)
    {
        _host = host;
        _shell = shell;
        profile = host.Settings.Profile;
        NameParts = [.. FileNameParts.Parse(host.Settings.FileNamePattern)
            .Select(p => new FileNamePartViewModel(p.Token, p.IsIncluded, OnNamePartsChanged))];
        isYouTubeConfigured = YouTubeAuthService.IsConfigured;
        isYouTubeAuthorized = YouTubeAuthService.IsAuthorized;

        PickFolder = PickFolderWithDialog;
        PickFile = PickFileWithDialog;
        PickSaveFile = PickSaveFileWithDialog;
        ProbeDuration = path => new VideoCutterService().GetDurationAsync(path);
        Authorize = ct => new YouTubeAuthService().GetAccessTokenAsync(ct);
        SignOut = YouTubeAuthService.SignOut;
        CleanTempFiles = TempCleanup.CleanAll;
        BuildOcrImages = path => Task.Run(() => OcrCheck.BuildAsync(path));
        OpenPath = OpenWithShell;
        shell.PropertyChanged += OnShellPropertyChanged;
    }

    // ---- テストで差し替える処理 ----

    /// <summary>フォルダを選ぶ（題・最初に開く場所 → 選んだフォルダ。やめたら null）。</summary>
    internal Func<string, string?, string?> PickFolder { get; set; }

    /// <summary>ファイルを選ぶ（題・種類の絞り込み・最初に開く場所 → 選んだファイル。やめたら null）。</summary>
    internal Func<string, string, string?, string?> PickFile { get; set; }

    /// <summary>保存先のファイルを選ぶ（題・種類の絞り込み・既定のファイル名 → 選んだパス。やめたら null）。</summary>
    internal Func<string, string, string, string?> PickSaveFile { get; set; }

    /// <summary>音声・動画の長さ（秒）を調べる。</summary>
    internal Func<string, Task<double>> ProbeDuration { get; set; }

    /// <summary>YouTube と連携する（ブラウザで Google の認可）。</summary>
    internal Func<CancellationToken, Task<string>> Authorize { get; set; }

    /// <summary>YouTube との連携を解除する（保存したトークンを消す）。</summary>
    internal Action SignOut { get; set; }

    /// <summary>一時ファイルを消し、消した大きさ（バイト）を返す。</summary>
    internal Func<long> CleanTempFiles { get; set; }

    /// <summary>試合ファイルから OCR の確認画像を作る。</summary>
    internal Func<string, Task<OcrCheckReport>> BuildOcrImages { get; set; }

    /// <summary>フォルダ・URL を既定のアプリで開く。</summary>
    internal Action<string> OpenPath { get; set; }

    private AppSettings Settings => _host.Settings;

    private void Save() => _host.SaveSettings();

    /// <summary>このページが表示されたとき（スタジオや初回ガイドで変わった値を映す）。</summary>
    public void OnShown()
    {
        NotifySaveRoot();
        NotifyShortDefaults();
        RefreshYouTubeState();
        NotifyFFmpeg();
        OnPropertyChanged(nameof(CanCleanTemp));
        OnPropertyChanged(nameof(CleanTempHint));
        ClearThumbnailsResult = null;
        NotifyThumbnailCache();
        OnShownSchedule();
    }

    // ---- 節（左の一覧） ----

    /// <summary>選んだ節（画面はその節まで移る）。</summary>
    [ObservableProperty]
    private SettingsSection selectedSection;

    /// <summary>節を選んだことを画面に知らせる（画面はその節まで移る。スクロールで選び直したときは画面が無視する）。</summary>
    public event EventHandler<SettingsSection>? SectionRequested;

    // クリック・キーボード・支援技術のどれで選んでも移る
    partial void OnSelectedSectionChanged(SettingsSection value) => SectionRequested?.Invoke(this, value);

    /// <summary>節へ移る（同じ節をもう一度選んでも移る）。</summary>
    [RelayCommand]
    private void ShowSection(SettingsSection section)
    {
        if (SelectedSection == section)
        {
            SectionRequested?.Invoke(this, section);
        }
        else
        {
            SelectedSection = section;
        }
    }

    // ---- 検出（I01・I02） ----

    /// <summary>検出プロファイル。変えたら次の取り込みから使う。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    private DetectionProfile profile;

    partial void OnProfileChanged(DetectionProfile value)
    {
        Settings.Profile = value;
        DetectionError = null;
        Save();
        NotifyDetection();
    }

    /// <summary>詳細パラメータを編集できる（カスタムのときだけ。試合とみなす長さは全プロファイル共通で常に編集できる）。</summary>
    public bool IsCustom => Profile == DetectionProfile.Custom;

    /// <summary>無音と暗転を両方オフにしようとしたときの案内。</summary>
    [ObservableProperty]
    private string? detectionError;

    // 画面に出す値（カスタム以外はそのプロファイルの固定値）
    private DetectionParameters Shown => DetectionProfiles.Resolve(Profile, Settings.CustomDetection);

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

    /// <summary>試合とみなす長さ（秒。全プロファイル共通）。</summary>
    public double BattleMinSeconds
    {
        get => Settings.BattleMinSeconds;
        set
        {
            var seconds = (int)Math.Round(value);
            if (seconds == Settings.BattleMinSeconds)
            {
                return;
            }

            Settings.BattleMinSeconds = seconds;
            Save();
            OnPropertyChanged();
        }
    }

    private void UpdateCustom(Func<DetectionParameters, DetectionParameters> change)
    {
        if (!IsCustom)
        {
            NotifyDetection(); // 編集できない値は表示を戻す
            return;
        }

        var next = change(Settings.CustomDetection);
        if (!next.SilenceEnabled && !next.BlackEnabled)
        {
            DetectionError = "無音と暗転の少なくとも一方はオンにしてください。";
            NotifyDetection();
            return;
        }

        DetectionError = null;
        if (next == Settings.CustomDetection)
        {
            return;
        }

        Settings.CustomDetection = next;
        Save();
        NotifyDetection();
    }

    /// <summary>「既定に戻す」: 詳細パラメータと試合とみなす長さを標準の値に戻す。</summary>
    [RelayCommand]
    private void ResetDetection()
    {
        Settings.CustomDetection = DetectionProfiles.Defaults;
        DetectionError = null;
        Save();
        NotifyDetection();
    }

    private const string SettingsFileFilter = "設定ファイル (*.xml)|*.xml|すべてのファイル (*.*)|*.*";

    /// <summary>「書き出す…」: 検出プロファイルと詳細パラメータを設定ファイル（既定 setting.xml）に書き出す。</summary>
    [RelayCommand]
    private void ExportDetection()
    {
        if (PickSaveFile("検出の設定を書き出す", SettingsFileFilter, DetectionSettingsFile.DefaultFileName) is not { } path)
        {
            return;
        }

        try
        {
            DetectionSettingsFile.Write(path, Profile, Settings.CustomDetection);
            _shell.ShowToast(new ShellToast($"検出の設定を書き出しました（{Path.GetFileName(path)}）。", null, null, IsError: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Settings.ExportDetection", ex.Message);
            _shell.ShowToast(new ShellToast("設定ファイルを書き出せませんでした。書き込める場所を選んでください。", null, null, IsError: true));
        }
    }

    /// <summary>「読み込む…」: 設定ファイルの検出プロファイルと詳細パラメータに置き換える（不正なら何も変えない）。</summary>
    [RelayCommand]
    private void ImportDetection()
    {
        if (PickFile("検出の設定を読み込む", SettingsFileFilter, null) is not { } path)
        {
            return;
        }

        DetectionSettings loaded;
        try
        {
            loaded = DetectionSettingsFile.Read(path);
        }
        catch (DetectionSettingsFileException ex)
        {
            AppLog.Warn("Settings.ImportDetection", $"{Path.GetFileName(path)}: {ex.Message}");
            _shell.ShowToast(new ShellToast($"読み込めませんでした。{ex.Message}", null, null, IsError: true));
            return;
        }

        Settings.CustomDetection = loaded.Custom;
        DetectionError = null;
        if (Profile == loaded.Profile)
        {
            Save();
            NotifyDetection();
        }
        else
        {
            Profile = loaded.Profile; // 保存と表示の更新は OnProfileChanged で
        }

        _shell.ShowToast(new ShellToast(
            $"検出の設定を読み込みました（{DetectionProfiles.Label(loaded.Profile)}）。次の取り込みから使います。", null, null, IsError: false));
    }

    private void NotifyDetection()
    {
        foreach (var name in (string[])[nameof(SilenceEnabled), nameof(SilenceThresholdDb), nameof(SilenceHoldMs), nameof(BlackEnabled),
                     nameof(BlackScanSeconds), nameof(BlackHoldMs), nameof(BattleMinSeconds)])
        {
            OnPropertyChanged(name);
        }
    }

    // ---- 保存先と命名（I03〜I05） ----

    public string SaveRootText => string.IsNullOrWhiteSpace(Settings.SaveRoot) ? "まだ決めていません" : Settings.SaveRoot!;

    public bool HasSaveRoot => !_host.NeedsSaveRoot;

    /// <summary>保存ルートに書き込めなかった理由（ERR-13）。</summary>
    [ObservableProperty]
    private string? saveRootError;

    [RelayCommand]
    private void ChooseSaveRoot()
    {
        var initial = Directory.Exists(Settings.SaveRoot) ? Settings.SaveRoot : _host.SuggestSaveRoot();
        if (PickFolder("試合の保存先（保存ルート）を選ぶ", initial) is { } folder)
        {
            SetSaveRoot(folder);
        }
    }

    /// <summary>保存ルートを変える（保存済みの試合は移動しない）。書き込めなければ理由を出す。</summary>
    public void SetSaveRoot(string folder)
    {
        try
        {
            _host.SetSaveRoot(folder);
            SaveRootError = null;
        }
        catch (SaveRootUnavailableException ex)
        {
            var (summary, hint, _) = FriendlyError.Describe(ex);
            SaveRootError = $"{summary} {hint}".Trim();
        }

        NotifySaveRoot();
        _shell.NotifySetupChanged();
    }

    private void NotifySaveRoot()
    {
        OnPropertyChanged(nameof(SaveRootText));
        OnPropertyChanged(nameof(HasSaveRoot));
    }

    /// <summary>ファイル名の部品（並び順。外した部品も後ろに並ぶ）。</summary>
    public ObservableCollection<FileNamePartViewModel> NameParts { get; }

    public string FileNameExample => $"例: {FileNameParts.Example(Settings.FileNamePattern)}";

    [RelayCommand(CanExecute = nameof(CanMoveNamePartLeft))]
    private void MoveNamePartLeft(FileNamePartViewModel? part) => MoveNamePart(part, -1);

    private bool CanMoveNamePartLeft(FileNamePartViewModel? part) => part is not null && NameParts.IndexOf(part) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveNamePartRight))]
    private void MoveNamePartRight(FileNamePartViewModel? part) => MoveNamePart(part, 1);

    private bool CanMoveNamePartRight(FileNamePartViewModel? part) =>
        part is not null && NameParts.IndexOf(part) is var i && i >= 0 && i < NameParts.Count - 1;

    private void MoveNamePart(FileNamePartViewModel? part, int offset)
    {
        var index = part is null ? -1 : NameParts.IndexOf(part);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= NameParts.Count)
        {
            return;
        }

        NameParts.Move(index, target);
        MoveNamePartLeftCommand.NotifyCanExecuteChanged();
        MoveNamePartRightCommand.NotifyCanExecuteChanged();
        OnNamePartsChanged();
    }

    private void OnNamePartsChanged()
    {
        Settings.FileNamePattern = FileNameParts.Compose(NameParts.Select(p => new FileNamePartSetting(p.Token, p.IsIncluded)));
        Save();
        OnPropertyChanged(nameof(FileNameExample));
    }

    /// <summary>保存のたびに保存先を確認する（v1.x の動き）。</summary>
    public bool AskSaveFolderEveryTime
    {
        get => Settings.AskSaveFolderEveryTime;
        set
        {
            Settings.AskSaveFolderEveryTime = value;
            Save();
            OnPropertyChanged();
        }
    }

    // ---- ショートの既定（I06） ----

    private ShortFormSettings Short => Settings.ShortForm;

    public IReadOnlyList<PresetDefinition> Presets => PresetCatalog.All;

    /// <summary>出力先（プラットフォーム）。変えると帯の高さもその既定に戻る。</summary>
    public PresetDefinition ShortPreset
    {
        get => PresetCatalog.Get(Short.Preset);
        set
        {
            if (value is not null && value.Preset != Short.Preset)
            {
                ChangeShort(s => ShortDefaults.ApplyPreset(s, value.Preset));
            }
        }
    }

    public IReadOnlyList<int> FpsOptions { get; } = [30, 60];

    public int ShortFps
    {
        get => Short.Fps;
        set => ChangeShort(s => s.Fps = value);
    }

    public bool ShortUseGpu
    {
        get => Short.UseGpu;
        set => ChangeShort(s => s.UseGpu = value);
    }

    /// <summary>タイトルの既定文（1 行＝タイトルの 1 行。差し込みの語を使える）。</summary>
    public string ShortTitleText
    {
        get => ShortDefaults.TitleText(Short);
        set
        {
            if (value != ShortDefaults.TitleText(Short))
            {
                ChangeShort(s => ShortDefaults.SetTitleText(s, value));
            }
        }
    }

    public string ShortBgmText => string.IsNullOrEmpty(Short.BgmPath) ? "なし" : Path.GetFileName(Short.BgmPath);

    public bool HasShortBgm => !string.IsNullOrEmpty(Short.BgmPath);

    [RelayCommand]
    private async Task ChooseBgmAsync()
    {
        var initial = AppSettings.ExistingOrNull(Settings.LastBgmFolder);
        if (PickFile("BGM を選ぶ", "音声ファイル|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg", initial) is not { } path)
        {
            return;
        }

        double duration;
        try
        {
            duration = await ProbeDuration(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Settings.ChooseBgm", ex);
            _shell.ShowToast(new ShellToast("BGM の長さを読み取れませんでした。別のファイルを選んでください。", null, null, IsError: true));
            return;
        }

        Settings.LastBgmFolder = Path.GetDirectoryName(path);
        ChangeShort(s =>
        {
            s.BgmPath = path;
            s.BgmInSec = 0;
            s.BgmOutSec = duration;
        });
    }

    [RelayCommand]
    private void ClearBgm() => ChangeShort(s =>
    {
        s.BgmPath = null;
        s.BgmInSec = 0;
        s.BgmOutSec = 0;
    });

    private void ChangeShort(Action<ShortFormSettings> change)
    {
        ShortDefaults.Ensure(Short);
        change(Short);
        Save();
        NotifyShortDefaults();
    }

    private void NotifyShortDefaults()
    {
        foreach (var name in (string[])[nameof(ShortPreset), nameof(ShortFps), nameof(ShortUseGpu), nameof(ShortTitleText),
                     nameof(ShortBgmText), nameof(HasShortBgm)])
        {
            OnPropertyChanged(name);
        }
    }

    // ---- 共通 ----

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.IsFFmpegAvailable) or nameof(ShellViewModel.FFmpegNotFoundText):
                NotifyFFmpeg();
                break;
            case nameof(ShellViewModel.ActiveJobs) or nameof(ShellViewModel.PendingReviewCount):
                OnPropertyChanged(nameof(CanCleanTemp));
                OnPropertyChanged(nameof(CleanTempHint));
                CleanTempCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    private static string? PickFolderWithDialog(string title, string? initial)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    private static string? PickFileWithDialog(string title, string filter, string? initial)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        if (Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static string? PickSaveFileWithDialog(string title, string filter, string fileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = fileName, DefaultExt = ".xml", AddExtension = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static void OpenWithShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Warn("Settings.Open", ex.Message);
        }
    }
}
