using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 出力設定（fps/GPU）・書き出しファイル名の組み立て・書き出しジョブに渡すスナップショットの生成。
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

    /// <summary>
    /// 現在の編集内容のスナップショットを書き出しジョブ用に作る。
    /// オーバーレイPNGを生成し、対戦カードはジョブ専用にコピーして、エディタの寿命から独立させる。
    /// 失敗時は null（トーストで通知）。**UIスレッドから呼ぶこと**（オーバーレイ描画のため）。
    /// </summary>
    public ShortFormRenderInput? BuildRenderInput(string outputPath)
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

        return new ShortFormRenderInput(request, ThumbnailTime, owned);
    }
}
