using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.YouTube;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Services.YouTube;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>YouTube アップロード画面（SCR-11）の ViewModel。認証は初回アップロード時にまとめて行う。</summary>
public partial class YouTubeUploadViewModel : ObservableObject
{
    private readonly YouTubeUploadService _upload = new();
    private CancellationTokenSource? _cts;

    public YouTubeUploadViewModel(string filePath)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        title = Path.GetFileNameWithoutExtension(filePath);
        NeedsConfig = !YouTubeUploadService.IsConfigured;
    }

    public string FilePath { get; }
    public string FileName { get; }

    /// <summary>OAuth クライアント設定が未配置か（配置手順を案内する）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormVisible))]
    private bool needsConfig;

    /// <summary>入力フォーム/操作を表示するか（設定済みのとき）。</summary>
    public bool FormVisible => !NeedsConfig;

    public string ConfigPath => YouTubeClientConfig.ConfigPath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    private string title = "";

    [ObservableProperty]
    private string description = "";

    /// <summary>タグ（空白・カンマ・# 区切りで入力）。</summary>
    [ObservableProperty]
    private string tagsText = "";

    /// <summary>公開範囲（0=非公開, 1=限定公開, 2=公開）。既定は安全側の非公開。</summary>
    public IReadOnlyList<string> PrivacyLabels { get; } = ["非公開", "限定公開", "公開"];

    [ObservableProperty]
    private int selectedPrivacyIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusyOrDone))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool isUploading;

    [ObservableProperty]
    private double progress;

    [ObservableProperty]
    private string status = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string? resultUrl;

    public bool HasResult => !string.IsNullOrEmpty(ResultUrl);
    public bool IsBusyOrDone => IsUploading;

    private bool CanUpload() => !IsUploading && !string.IsNullOrWhiteSpace(Title);

    [RelayCommand(CanExecute = nameof(CanUpload))]
    private async Task Upload()
    {
        _cts = new CancellationTokenSource();
        IsUploading = true;
        ResultUrl = null;
        Progress = 0;
        Status = YouTubeTokenStatus();
        try
        {
            var metadata = new YouTubeUploadMetadata
            {
                Title = Title.Trim(),
                Description = Description,
                Tags = ParseTags(TagsText),
                Privacy = (YouTubePrivacy)SelectedPrivacyIndex,
            };
            var progress = new Progress<double>(p => { Progress = p; Status = $"アップロード中... {p:F0}%"; });
            var url = await _upload.UploadAsync(FilePath, metadata, progress, _cts.Token);

            ResultUrl = url;
            Status = "アップロードが完了しました。";
            // 作成ファイルを「アップロード済み」に（ショート化動画一覧に反映）
            AppSettings.Instance.SetUploaded(FilePath, true);
        }
        catch (OperationCanceledException)
        {
            Status = "アップロードをキャンセルしました。";
        }
        catch (Exception ex)
        {
            AppLog.Error("YouTubeUpload", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            Status = string.IsNullOrEmpty(hint) ? summary : $"{summary} {hint}";
            NeedsConfig = !YouTubeUploadService.IsConfigured;
        }
        finally
        {
            IsUploading = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private bool CanCancel() => IsUploading;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void OpenResult()
    {
        if (!string.IsNullOrEmpty(ResultUrl))
        {
            try { Process.Start(new ProcessStartInfo(ResultUrl) { UseShellExecute = true }); } catch { }
        }
    }

    [RelayCommand]
    private void CopyResult()
    {
        if (!string.IsNullOrEmpty(ResultUrl))
        {
            try { System.Windows.Clipboard.SetText(ResultUrl); } catch { }
        }
    }

    /// <summary>OAuth クライアント設定を置くフォルダ（%APPDATA%\SmashSnapShot）を開く。</summary>
    [RelayCommand]
    private void OpenConfigFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppDataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.AppDataDir) { UseShellExecute = true });
        }
        catch { }
        NeedsConfig = !YouTubeUploadService.IsConfigured;
    }

    private static string YouTubeTokenStatus() =>
        YouTubeAuthService.IsAuthorized ? "アップロードを開始しています..." : "ブラウザで Google の認可を行ってください...";

    // 空白・カンマ・# 区切り。先頭の # を除去し、空・重複を除く。
    private static List<string> ParseTags(string text) =>
        text.Split([' ', '\t', ',', '　', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.TrimStart('#').Trim())
            .Where(t => t.Length > 0)
            .Distinct()
            .ToList();
}
