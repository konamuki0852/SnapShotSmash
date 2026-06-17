using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Resources;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 出力設定（fps/GPU）と、書き出しファイル名の組み立て・保存先選択・レンダリング実行。
public partial class ShortFormEditorViewModel
{
    // ===== 出力 =====
    public IReadOnlyList<int> FpsOptions { get; } = new[] { 30, 60 };
    [ObservableProperty] private int fps = 30;
    [ObservableProperty] private bool useGpu = true;

    /// <summary>出力設定を既定（30fps・GPU有効）に戻す。</summary>
    [RelayCommand]
    private void ResetOutput()
    {
        Fps = 30;
        UseGpu = true;
    }

    // ===== 書き出し =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotExporting))]
    private bool isExporting;

    public bool NotExporting => !IsExporting;

    [ObservableProperty] private int exportProgress;
    [ObservableProperty] private string statusMessage = "";
    [ObservableProperty] private string? resultPath;

    /// <summary>
    /// 既定の書き出しファイル名を組み立てる：
    /// 元ファイル名 + プラットフォーム略称(X.com→X / YouTube→Y) + ツイート用タグ。
    /// ＃と空白はファイル名にそのまま使う（Windowsで有効な文字）。
    /// </summary>
    /// <summary>書き出しファイル名のプレビュー（プリセットやタグの変更で更新）。</summary>
    public string ExportFileNamePreview => BuildExportFileName();

    private string BuildExportFileName()
    {
        var orig = Path.GetFileNameWithoutExtension(FilePath);
        var platform = SelectedPreset.Preset == ShortFormPreset.YouTubeShorts ? "Y" : "X";
        var tags = (TweetTags ?? "").Trim(); // ＃・空白はそのまま

        var combined = string.Join("_",
            new[] { orig, platform, tags }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var safe = SanitizeFileName(combined);
        if (safe.Length > 120) safe = safe[..120]; // 長すぎ防止
        return safe + ".mp4";
    }

    /// <summary>ファイル名に使えない文字だけ除去（＃・空白は有効なので残す）。</summary>
    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return cleaned.Length == 0 ? "short" : cleaned;
    }

    public string? PrepareExportPath()
    {
        var keep = ComputeKeepRanges();
        if (keep.Sum(r => r.Item2 - r.Item1) <= 0.1)
        {
            System.Windows.MessageBox.Show("残る区間がありません。トリミング範囲や中間カットを見直してください。",
                "ショート動画化", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return null;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "ショート動画の保存先",
            Filter = "MP4動画|*.mp4",
            FileName = BuildExportFileName(),
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastShortOutputFolder)
                               ?? Path.GetDirectoryName(FilePath) ?? ""
        };
        if (dialog.ShowDialog() != true) return null;

        var outDir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrEmpty(outDir))
        {
            AppSettings.Instance.LastShortOutputFolder = outDir;
            AppSettings.Instance.Save();
        }
        return dialog.FileName;
    }

    // 書き出しのキャンセル用
    private CancellationTokenSource? _renderCts;

    /// <summary>実行中の書き出しを中止する。</summary>
    [RelayCommand]
    private void CancelRender()
    {
        _renderCts?.Cancel();
        StatusMessage = UiStrings.CancelingStatus;
    }

    /// <summary>指定の保存先へレンダリングする（進捗はExportProgress/StatusMessageに反映）。</summary>
    public async Task RenderToAsync(string outputPath)
    {
        IsExporting = true;
        ExportProgress = 0;
        ResultPath = null;
        StatusMessage = "オーバーレイを生成中...";

        _renderCts?.Dispose();
        _renderCts = new CancellationTokenSource();
        var ct = _renderCts.Token;

        // オーバーレイPNGはUIスレッドで生成（このVMをDataContextに）
        string overlayPng;
        try
        {
            overlayPng = OverlayImageRenderer.RenderToTempPng(this);
        }
        catch (Exception ex)
        {
            AppLog.Error("OverlayRender", ex);
            StatusMessage = $"オーバーレイ生成に失敗しました: {ex.Message}";
            IsExporting = false;
            return;
        }

        BgmOptions? bgm = BgmEnabled
            ? new BgmOptions(BgmPath!, BgmInSec, BgmOutSec, BgmVolume, BgmFadeIn, BgmFadeOut, BgmLoop)
            : null;

        var matchup = MatchupEnabled && MatchupCardPath is not null && File.Exists(MatchupCardPath)
            ? MatchupCardPath : null;

        var request = new ShortFormRenderRequest(
            FilePath, overlayPng, ComputeKeepRanges(), VideoY, OrigVolume, bgm, Fps, UseGpu, outputPath,
            matchup);

        StatusMessage = "書き出し中...";
        var progress = new Progress<int>(p => { ExportProgress = p; });
        try
        {
            await _render.RenderAsync(request, progress, ct);

            // 指定時間のフレームを出力動画のカバー画像として埋め込む
            try
            {
                StatusMessage = "サムネイルを埋め込み中...";
                var coverJpg = Path.Combine(TempDir, $"cover_{Guid.NewGuid():N}.jpg");
                await _cutter.ExtractFrameAsync(FilePath, ThumbnailTime, coverJpg, 1280);
                if (File.Exists(coverJpg))
                {
                    await _cutter.EmbedThumbnailAsync(outputPath, coverJpg);
                    try { File.Delete(coverJpg); } catch { }
                }
            }
            catch { /* サムネ埋め込み失敗でも本体は成功扱い */ }

            ResultPath = outputPath;
            StatusMessage = "ショート動画を書き出しました！";
            ExportProgress = 100;
        }
        catch (OperationCanceledException)
        {
            // 中止: 書きかけの出力ファイルを片付ける
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
            ExportProgress = 0;
            StatusMessage = "書き出しをキャンセルしました。";
        }
        catch (Exception ex)
        {
            AppLog.Error("ShortFormRender", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            StatusMessage = string.IsNullOrEmpty(hint) ? summary : $"{summary}\n{hint}";
        }
        finally
        {
            IsExporting = false;
            _renderCts?.Dispose();
            _renderCts = null;
            try { File.Delete(overlayPng); } catch { }
        }
    }

    [RelayCommand]
    private void OpenResultFolder()
    {
        if (ResultPath is null || !File.Exists(ResultPath)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ResultPath}\"") { UseShellExecute = true });
    }
}
