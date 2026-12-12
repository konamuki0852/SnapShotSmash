using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Wpf.ViewModels;

// 設定の YouTube 連携（I07）・キャラ名の認識（I08）・FFmpeg・その他（I09）
public sealed partial class SettingsPageViewModel
{
    // ---- YouTube 連携（I07） ----

    /// <summary>OAuth クライアント設定（youtube_client.json）を置いたか。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YouTubeStatusText), nameof(CanConnectYouTube))]
    [NotifyCanExecuteChangedFor(nameof(ConnectYouTubeCommand))]
    private bool isYouTubeConfigured;

    /// <summary>連携済み（リフレッシュトークンがある）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YouTubeStatusText), nameof(CanConnectYouTube))]
    [NotifyCanExecuteChangedFor(nameof(ConnectYouTubeCommand))]
    private bool isYouTubeAuthorized;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectYouTubeCommand))]
    private bool isConnecting;

    [ObservableProperty]
    private string? connectError;

    public string YouTubeStatusText =>
        IsYouTubeAuthorized ? "連携済み"
        : IsYouTubeConfigured ? "まだ連携していません"
        : "連携の準備ができていません（OAuth クライアントの設定ファイルがありません）";

    public bool CanConnectYouTube => IsYouTubeConfigured && !IsYouTubeAuthorized;

    public string YouTubeConfigPath => YouTubeClientConfig.ConfigPath;

    [RelayCommand(CanExecute = nameof(CanConnectYouTubeNow))]
    private async Task ConnectYouTubeAsync()
    {
        IsConnecting = true;
        ConnectError = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Authorize(cts.Token);
            IsYouTubeAuthorized = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Settings.ConnectYouTube", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            ConnectError = $"{summary} {hint}".Trim();
        }
        finally
        {
            IsConnecting = false;
        }
    }

    private bool CanConnectYouTubeNow => CanConnectYouTube && !IsConnecting;

    /// <summary>連携を解除する（この PC に保存した認可を消す。投稿済みの動画は消えない）。</summary>
    [RelayCommand]
    private void DisconnectYouTube()
    {
        SignOut();
        IsYouTubeAuthorized = false;
        _shell.ShowToast(new ShellToast("YouTube との連携を解除しました。投稿済みの動画はそのまま残ります。", null, null, IsError: false));
    }

    /// <summary>設定ファイルを置いたか・連携済みかを確かめ直す。</summary>
    [RelayCommand]
    private void RefreshYouTubeState()
    {
        IsYouTubeConfigured = YouTubeAuthService.IsConfigured;
        IsYouTubeAuthorized = YouTubeAuthService.IsAuthorized;
    }

    [RelayCommand]
    private void OpenYouTubeConfigFolder()
    {
        Directory.CreateDirectory(AppPaths.AppDataDir);
        OpenPath(AppPaths.AppDataDir);
    }

    public string TitleTemplate
    {
        get => Settings.YouTube.TitleTemplate;
        set
        {
            Settings.YouTube.TitleTemplate = value;
            Save();
        }
    }

    public string DescriptionTemplate
    {
        get => Settings.YouTube.DescriptionTemplate;
        set
        {
            Settings.YouTube.DescriptionTemplate = value;
            Save();
        }
    }

    /// <summary>常に付けるタグ（カンマ区切り。自分/相手キャラは投稿時に自動で足す）。</summary>
    public string FixedTagsText
    {
        get => TagListText.Format(Settings.YouTube.FixedTags);
        set
        {
            Settings.YouTube.FixedTags = TagListText.Parse(value);
            Save();
            OnPropertyChanged(); // 整えた形で表示し直す
        }
    }

    /// <summary>公開範囲の既定。</summary>
    public YouTubePrivacy DefaultPrivacy
    {
        get => UploadDraftBuilder.ParsePrivacy(Settings.YouTube.DefaultPrivacy);
        set
        {
            Settings.YouTube.DefaultPrivacy = value switch
            {
                YouTubePrivacy.Private => "private",
                YouTubePrivacy.Public => "public",
                _ => "unlisted",
            };
            Save();
            OnPropertyChanged();
        }
    }

    /// <summary>投稿のとき公開範囲を選べるようにする（Google の審査を通ったクライアントのときだけオン）。</summary>
    public bool PrivacyChoiceAllowed
    {
        get => Settings.YouTube.PrivacyChoiceAllowed;
        set
        {
            Settings.YouTube.PrivacyChoiceAllowed = value;
            Save();
            OnPropertyChanged();
        }
    }

    public string TokenHelpText => "差し込める語: {相手キャラ} {自分キャラ} {世界戦闘力} {世界戦闘力の万単位} {勝敗} {日付} {番号}";

    // ---- キャラ名の認識（I08） ----

    private const string NoFighter = "（指定しない）";

    /// <summary>自分キャラの既定の候補（先頭は「指定しない」）。</summary>
    public IReadOnlyList<string> FighterOptions { get; } =
        [NoFighter, .. FighterNames.Defaults.Values.Distinct().Order(StringComparer.Create(CultureInfo.GetCultureInfo("ja-JP"), false))];

    /// <summary>自分キャラを判定できないときに使うキャラ。</summary>
    public string DefaultMyFighter
    {
        get => Settings.DefaultMyFighter ?? NoFighter;
        set
        {
            Settings.DefaultMyFighter = string.IsNullOrEmpty(value) || value == NoFighter ? null : value;
            Save();
            OnPropertyChanged();
        }
    }

    /// <summary>キャラ名の対応表を保存した（SCR-05）。保存済みの試合へ反映する方法を案内する。</summary>
    public void OnFighterMapSaved() => _shell.ShowToast(new ShellToast(
        "キャラ名の対応表を保存しました。次の取り込みから使います。保存済みの試合は ② 試合 で選んで「判定し直す」と反映できます。",
        "② 試合へ", () => _shell.NavigateCommand.Execute(ShellPage.Library), IsError: false));

    [ObservableProperty]
    private bool isBuildingOcr;

    /// <summary>
    /// 「OCR 画像を確認」（SCR-06）: 試合ファイルを選び、対戦カードの切り出しと認識結果の画像を作る。
    /// やめた・作れなかったときは null（作れなかった理由は通知する）。
    /// </summary>
    public async Task<OcrCheckReport?> BuildOcrCheckAsync()
    {
        if (IsBuildingOcr)
        {
            return null;
        }

        var cutFolder = string.IsNullOrWhiteSpace(Settings.SaveRoot) ? null : Path.Combine(Settings.SaveRoot, SavePathRule.CutFolderName);
        var filter = "試合ファイル|" + string.Join(";", VideoFileTypes.Extensions.Select(e => "*" + e));
        if (PickFile("OCR を確かめる試合ファイルを選ぶ", filter, cutFolder) is not { } path)
        {
            return null;
        }

        IsBuildingOcr = true;
        try
        {
            var report = await BuildOcrImages(path);
            if (report.Images.Count > 0)
            {
                return report;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Error("Settings.OcrCheck", ex);
        }
        finally
        {
            IsBuildingOcr = false;
        }

        _shell.ShowToast(new ShellToast("OCR 画像を作れませんでした（試合ファイルから対戦カードの画面を取り出せませんでした）。", null, null, IsError: true));
        return null;
    }

    // ---- FFmpeg・その他（I09） ----

    public string FFmpegStatusText => _shell.IsFFmpegAvailable switch
    {
        true => "見つかりました",
        false => "見つかりません。取り込みとショートの書き出しに必要です",
        null => "確認しています…",
    };

    public string? FFmpegPathText => _shell.IsFFmpegAvailable == true ? FFmpegLocator.ResolveFFmpegFullPath() : null;

    public bool IsFFmpegMissing => _shell.IsFFmpegAvailable == false;

    public string FFmpegInstallHint => SetupTexts.FFmpegInstallHint;

    /// <summary>確かめても見つからなかったときの一文（時刻つき）。</summary>
    public string? FFmpegNotFoundText => _shell.FFmpegNotFoundText;

    private void NotifyFFmpeg()
    {
        OnPropertyChanged(nameof(FFmpegStatusText));
        OnPropertyChanged(nameof(FFmpegPathText));
        OnPropertyChanged(nameof(IsFFmpegMissing));
        OnPropertyChanged(nameof(FFmpegNotFoundText));
    }

    [RelayCommand]
    private async Task RecheckFFmpegAsync()
    {
        await _shell.RefreshSetupStateAsync();
        NotifyFFmpeg();
    }

    [RelayCommand]
    private void OpenFFmpegDownload() => OpenPath(SetupTexts.FFmpegDownloadUrl);

    /// <summary>ffmpeg.exe を置くフォルダ（アプリのフォルダ）を開く。</summary>
    [RelayCommand]
    private void OpenAppFolder() => OpenPath(SetupTexts.AppFolder);

    [RelayCommand]
    private void OpenLogFolder()
    {
        var folder = Path.Combine(AppPaths.AppDataDir, "logs");
        Directory.CreateDirectory(folder);
        OpenPath(folder);
    }

    /// <summary>一時ファイルを消してよい（使っている可能性のあるジョブ・確認待ちの録画が無い）。</summary>
    public bool CanCleanTemp => !_shell.HasActiveJobs && _shell.PendingReviewCount == 0 && !IsScheduleRunning();

    public string CleanTempHint => CanCleanTemp
        ? "処理の途中で残った一時ファイルを消します（試合・ショートのファイルは消えません）。"
        : "処理中のジョブ・確認待ちの録画・動いている自動分割があるあいだは消せません。";

    [ObservableProperty]
    private string? cleanTempResult;

    [RelayCommand(CanExecute = nameof(CanCleanTemp))]
    private void CleanTemp()
    {
        var bytes = CleanTempFiles();
        CleanTempResult = bytes > 0 ? $"{FileSizeFormat.Humanize(bytes)} を消しました。" : "消す一時ファイルはありませんでした。";
    }

    // ---- 覚えているサムネイル（SCR-19-I09・PRC-22 (3)） ----

    /// <summary>覚えているサムネイル（テストでは差し替える）。</summary>
    internal ThumbnailCache Thumbnails { get; set; } = ThumbnailCache.Shared;

    /// <summary>覚えているサムネイルがある（消すボタンを押せる）。</summary>
    public bool HasThumbnailCache => Thumbnails.Count > 0;

    public string ThumbnailCacheText => HasThumbnailCache
        ? $"一覧をすばやく出すため、表示したサムネイルを覚えています（いま {Thumbnails.Count} 枚・約 {FileSizeFormat.Humanize(Thumbnails.Bytes)}）。"
            + "画像が古いままのときや、メモリを空けたいときに消せます（ファイルは消えません）。"
        : "覚えているサムネイルはありません。";

    [ObservableProperty]
    private string? clearThumbnailsResult;

    [RelayCommand(CanExecute = nameof(HasThumbnailCache))]
    private void ClearThumbnails()
    {
        Thumbnails.Clear();
        ClearThumbnailsResult = "消しました。次に表示するときに読み直します。";
        NotifyThumbnailCache();
    }

    private void NotifyThumbnailCache()
    {
        OnPropertyChanged(nameof(HasThumbnailCache));
        OnPropertyChanged(nameof(ThumbnailCacheText));
        ClearThumbnailsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>確認（再構築）。表示中のみ。</summary>
    [ObservableProperty]
    private Prompt? prompt;

    [RelayCommand]
    private void AnswerPrompt(string? key) => Prompt?.Choose(key);

    /// <summary>
    /// 「試合データを再構築」: 確かめてから、保存ルートの動画と v1.x の記録から試合の一覧を作り直すジョブを出す。
    /// 試合データを開けなかったとき（ERR-12）は、開けなかったデータを別名で残して新しく作る（終わったら再起動が要る）。
    /// </summary>
    [RelayCommand]
    private async Task RebuildAsync()
    {
        var broken = _host.Db is null;
        var prompt = new Prompt(
            "試合データを再構築しますか？",
            "保存ルートの「カット」「ショート」にある動画と v1.x の記録から、試合の一覧を作り直します。\n"
            + "ファイル名に無い情報（キャラ名・手で直した値）は失われます。"
            + (broken
                ? "開けなかった試合データは別名で残します。終わったらアプリを再起動してください。"
                : "作り直す前の試合データは複製して残します。")
            + "動画ファイルは移動も削除もしません。",
            [new PromptChoice("rebuild", "再構築する", IsPrimary: true)]);
        Prompt = prompt;
        var answer = await prompt.Answer;
        Prompt = null;
        if (answer != "rebuild")
        {
            return;
        }

        _shell.ShowToast(_host.StartRebuild() is null
            ? new ShellToast("取り込みか再構築がまだ進んでいます。終わってからやり直してください。", null, null, IsError: true)
            : new ShellToast(broken
                ? "再構築を始めました。終わったらアプリを再起動すると、試合データが使えるようになります。"
                : "再構築を始めました。進み具合は左下のジョブで見られます。", null, null, IsError: false));
    }

    public string VersionText => $"バージョン {AppInfo.Version}";
}
