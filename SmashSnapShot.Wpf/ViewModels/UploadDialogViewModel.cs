using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// YouTube に投稿（SCR-11）の ViewModel。試合情報からテンプレートで下書きを作り（PRC-12 前段）、確かめてもらってから投稿ジョブを出す。
/// 連携がまだなら、投稿より先に連携を主ボタンにする。
/// </summary>
public sealed partial class UploadDialogViewModel : ObservableObject
{
    /// <summary>説明の上限文字数。</summary>
    public const int MaxDescriptionLength = 5000;

    private readonly AppHost _host;
    private readonly ShellViewModel _shell;

    public UploadDialogViewModel(AppHost host, ShellViewModel shell, ShortRecord shortRecord, MatchRecord? match)
    {
        _host = host;
        _shell = shell;
        Short = shortRecord;
        var template = host.Settings.YouTube;
        PrivacyLocked = !template.PrivacyChoiceAllowed;
        var draft = UploadDraftBuilder.Build(template, match is null ? new TokenValues() : TokenResolver.From(match), PrivacyLocked);
        title = draft.Title;
        description = draft.Description;
        Tags = [.. draft.Tags];
        privacy = draft.Privacy;
        IsConfigured = YouTubeAuthService.IsConfigured;
        isAuthorized = YouTubeAuthService.IsAuthorized;
        Authorize = ct => new YouTubeAuthService().GetAccessTokenAsync(ct);
        CreateUpload = (id, path, metadata) =>
        {
            var job = new UploadShortJob(id, path, metadata, _host.Shorts!);
            return (job.Keys, job.RunAsync);
        };
    }

    /// <summary>投稿するショート。</summary>
    public ShortRecord Short { get; }

    public string FileName => Path.GetFileName(Short.Path);

    /// <summary>OAuth クライアント設定（youtube_client.json）を置いたか。無ければ置き方を案内する。</summary>
    public bool IsConfigured { get; }

    /// <summary>連携済み（リフレッシュトークンがある）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountText), nameof(NeedsConnect))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    private bool isAuthorized;

    public string AccountText => IsAuthorized ? "連携済み" : "まだ連携していません";

    /// <summary>連携を先にする（設定はあるが未連携）。</summary>
    public bool NeedsConnect => IsConfigured && !IsAuthorized;

    /// <summary>連携の処理（ブラウザで Google の認可。テストでは差し替える）。</summary>
    internal Func<CancellationToken, Task<string>> Authorize { get; set; }

    /// <summary>投稿ジョブの対象キーと本体を作る（テストでは差し替える）。</summary>
    internal Func<long, string, YouTubeUploadMetadata, (IReadOnlyCollection<string> Keys, Func<JobContext, Task<object?>> Body)> CreateUpload { get; set; }

    // ---- 下書き（SCR-11-I02〜I05） ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleError))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    private string title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionError))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    private string description;

    public ObservableCollection<string> Tags { get; }

    [ObservableProperty]
    private string newTag = "";

    [ObservableProperty]
    private YouTubePrivacy privacy;

    /// <summary>公開範囲を限定公開に固定している（Google 未審査のクライアント）。</summary>
    public bool PrivacyLocked { get; }

    public string? TitleError => string.IsNullOrWhiteSpace(Title)
        ? "タイトルを入れてください"
        : Title.Length > UploadDraftBuilder.MaxTitleLength ? $"タイトルは {UploadDraftBuilder.MaxTitleLength} 文字までです（いま {Title.Length} 文字）" : null;

    public string? DescriptionError => Description.Length > MaxDescriptionLength
        ? $"説明は {MaxDescriptionLength} 文字までです（いま {Description.Length} 文字）"
        : null;

    /// <summary>タグの合計（カンマ区切りで数える）。</summary>
    public string TagsLengthText => $"タグ {string.Join(",", Tags).Length} / {UploadDraftBuilder.MaxTagsLength} 文字";

    [RelayCommand]
    private void AddTag()
    {
        var tag = NewTag.Trim().TrimStart('#').Trim();
        NewTag = "";
        if (tag.Length == 0 || Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Join(",", Tags.Append(tag)).Length > UploadDraftBuilder.MaxTagsLength)
        {
            _shell.ShowToast(new ShellToast($"タグは合計 {UploadDraftBuilder.MaxTagsLength} 文字までです。", null, null, IsError: true));
            return;
        }

        Tags.Add(tag);
        OnPropertyChanged(nameof(TagsLengthText));
    }

    [RelayCommand]
    private void RemoveTag(string tag)
    {
        Tags.Remove(tag);
        OnPropertyChanged(nameof(TagsLengthText));
    }

    // ---- 操作（SCR-11 操作 1〜3） ----

    /// <summary>閉じたいとき（投稿を始めた・取り消した）。</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private bool isConnecting;

    [ObservableProperty]
    private string? connectError;

    private bool CanConnect => !IsConnecting && IsConfigured;

    /// <summary>YouTube と連携する（ブラウザで認可して戻る）。</summary>
    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        IsConnecting = true;
        ConnectError = null;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await Authorize(cts.Token);
            IsAuthorized = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("YouTube.Connect", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            ConnectError = $"{summary} {hint}".Trim();
        }
        finally
        {
            IsConnecting = false;
        }
    }

    private bool CanUpload => IsAuthorized && TitleError is null && DescriptionError is null;

    /// <summary>「投稿する」: 投稿ジョブを投入して閉じる（進捗はジョブパネル、終わると投稿済みと URL を記録）。</summary>
    [RelayCommand(CanExecute = nameof(CanUpload))]
    private void Upload()
    {
        var metadata = new YouTubeUploadMetadata
        {
            Title = Title.Trim(),
            Description = Description,
            Tags = [.. Tags],
            Privacy = PrivacyLocked ? YouTubePrivacy.Unlisted : Privacy,
        };
        var (keys, body) = CreateUpload(Short.Id, Short.Path, metadata);
        try
        {
            _host.Jobs.Enqueue(JobKind.Upload, "YouTube 投稿", ShortsDisplay.Name(Short), keys, body);
        }
        catch (JobConflictException)
        {
            _shell.ShowToast(new ShellToast("このショートはすでに投稿中です。", null, null, IsError: true));
            return;
        }

        _shell.ShowToast(new ShellToast("投稿を始めました。進み具合は左下のジョブで見られます。", null, null, IsError: false));
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>OAuth クライアント設定を置くフォルダを開く（未配置のとき）。</summary>
    [RelayCommand]
    private void OpenConfigFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppDataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.AppDataDir) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            AppLog.Warn("YouTube.OpenConfigFolder", ex.Message);
        }
    }

    public string ConfigPath => YouTubeClientConfig.ConfigPath;
}
