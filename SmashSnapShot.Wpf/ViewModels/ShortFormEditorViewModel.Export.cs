using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 出力設定（fps/GPU）・書き出しファイル名の組み立て・保存先選択・キュー投入用ジョブの生成。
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

    // ===== 書き出しファイル名 =====
    /// <summary>書き出しファイル名のプレビュー（プリセットやタグの変更で更新）。</summary>
    public string ExportFileNamePreview => BuildExportFileName();

    // ファイル名の組み立ては純粋ロジックの ExportFileName に委譲（テスト対象）
    private string BuildExportFileName() =>
        ExportFileName.Build(Path.GetFileNameWithoutExtension(FilePath), SelectedPreset.Preset, TweetTags);

    /// <summary>保存先を選ぶ（残る区間の検証＋ダイアログ）。キャンセル/不正なら null。</summary>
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

    /// <summary>
    /// 現在の編集内容のスナップショットから書き出しジョブを作る（キュー投入用）。
    /// オーバーレイPNGを生成し、対戦カードはジョブ専用にコピーして、エディタの寿命から独立させる。
    /// 失敗時は null（トーストで通知）。**UIスレッドから呼ぶこと**（オーバーレイ描画のため）。
    /// </summary>
    public ShortFormRenderJob? BuildRenderJob(string outputPath)
    {
        string overlayPng;
        try
        {
            overlayPng = OverlayImageRenderer.RenderToTempPng(this);
        }
        catch (Exception ex)
        {
            AppLog.Error("OverlayRender", ex);
            ShowToast("オーバーレイ生成に失敗しました");
            return null;
        }

        var owned = new List<string> { overlayPng };

        // 対戦カードはエディタを閉じると CleanupTemp で消えるため、ジョブ専用にコピーして独立させる
        string? matchup = null;
        if (MatchupEnabled && MatchupCardPath is not null && File.Exists(MatchupCardPath))
        {
            try
            {
                matchup = Path.Combine(AppPaths.EnsureShortFormTempDir(), $"jobmatchup_{Guid.NewGuid():N}.png");
                File.Copy(MatchupCardPath, matchup, overwrite: true);
                owned.Add(matchup);
            }
            catch { matchup = null; }
        }

        BgmOptions? bgm = BgmEnabled
            ? new BgmOptions(BgmPath!, BgmInSec, BgmOutSec, BgmVolume, BgmFadeIn, BgmFadeOut, BgmLoop)
            : null;

        var request = new ShortFormRenderRequest(
            FilePath, overlayPng, ComputeKeepRanges(), VideoY, OrigVolume, bgm, Fps, UseGpu, outputPath, matchup);

        return new ShortFormRenderJob(request, ThumbnailTime, Path.GetFileName(outputPath), owned);
    }
}
