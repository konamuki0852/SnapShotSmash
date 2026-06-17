using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// プリセット選択、6行レイアウト（帯の高さ）、対戦カード、サムネイルなど見た目に関する状態。
public partial class ShortFormEditorViewModel
{
    // ===== プリセット =====
    public IReadOnlyList<PresetDefinition> Presets => PresetCatalog.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportFileNamePreview))]
    private PresetDefinition selectedPreset = PresetCatalog.Get(ShortFormPreset.YouTubeShorts);

    partial void OnSelectedPresetChanged(PresetDefinition value) => ApplyPreset(value.Preset);

    private void ApplyPreset(ShortFormPreset preset)
    {
        var def = PresetCatalog.Get(preset);
        SelectedPreset = def;
        StatusBarH = def.StatusBarH;
        TopControlsH = def.TopControlsH;
        TitleH = def.TitleH;
        BottomControlsH = def.BottomControlsH;
        MaxDurationSec = def.MaxDurationSec;
        // 残す範囲の長さをそのプラットフォームの最長尺に合わせる（総尺が分かっている場合）
        if (TotalDuration > 0)
            TrimEnd = Math.Min(TotalDuration, TrimStart + MaxDurationSec);
        RecomputeDuration();
    }

    /// <summary>レイアウト（帯の高さ）を現在プリセットの既定値に戻す。トリミングは変更しない。</summary>
    [RelayCommand]
    private void ResetLayout()
    {
        var def = SelectedPreset;
        StatusBarH = def.StatusBarH;
        TopControlsH = def.TopControlsH;
        TitleH = def.TitleH;
        BottomControlsH = def.BottomControlsH;
    }

    [ObservableProperty] private double maxDurationSec = 180;

    // ===== レイアウト（6行: ステータスバー/上部コントロール/タイトル/動画/コメント/下部コントロール） =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommentH))]
    [NotifyPropertyChangedFor(nameof(VideoY))]
    private double statusBarH = 130;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommentH))]
    [NotifyPropertyChangedFor(nameof(VideoY))]
    private double topControlsH = 120;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommentH))]
    [NotifyPropertyChangedFor(nameof(VideoY))]
    private double titleH = 240;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommentH))]
    [NotifyPropertyChangedFor(nameof(VideoY))]
    [NotifyPropertyChangedFor(nameof(MatchupStripHeight))]
    private double videoPixelHeight = 608;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommentH))]
    private double bottomControlsH = 340;

    /// <summary>コメント行は残りを吸収（黒背景）</summary>
    public double CommentH => Math.Max(0,
        PresetCatalog.CanvasHeight - StatusBarH - TopControlsH - TitleH - VideoPixelHeight - BottomControlsH);

    /// <summary>本体動画の上端Y（= ステータスバー + 上部コントロール + タイトル）。renderのpadに使う</summary>
    public double VideoY => StatusBarH + TopControlsH + TitleH;

    // ===== 対戦カード（3秒フレーム上半分を下部に合成） =====
    [ObservableProperty] private string? matchupCardPath;
    [ObservableProperty] private bool matchupEnabled = true;

    /// <summary>プレビュー用ストリップ高さ（本体動画の上7/8クロップ相当）</summary>
    public double MatchupStripHeight => VideoPixelHeight * VideoCutterService.MatchupCropRatio;

    // ===== サムネイル（出力動画のカバー画像。本動画の指定時間のフレーム） =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbnailTimeText))]
    private double thumbnailTime;

    /// <summary>選んだサムネ位置のプレビュー画像（一時ファイル）</summary>
    [ObservableProperty] private string? thumbnailPreviewPath;

    public string ThumbnailTimeText => $"{(int)ThumbnailTime / 60}:{ThumbnailTime % 60:00.0}";

    private CancellationTokenSource? _thumbCts;

    partial void OnThumbnailTimeChanged(double value) => _ = UpdateThumbnailPreviewAsync(value);

    /// <summary>サムネ位置のフレームをプレビュー生成する（ドラッグ中の連続変更はデバウンス）</summary>
    private async Task UpdateThumbnailPreviewAsync(double t)
    {
        _thumbCts?.Cancel();
        var cts = new CancellationTokenSource();
        _thumbCts = cts;
        try
        {
            await Task.Delay(200, cts.Token); // 連続生成を抑制
            var outPath = Path.Combine(TempDir, $"thumbprev_{Guid.NewGuid():N}.jpg");
            await _cutter.ExtractFrameAsync(FilePath, t, outPath, 480);
            if (cts.Token.IsCancellationRequested) { try { File.Delete(outPath); } catch { } return; }

            var prev = ThumbnailPreviewPath;
            ThumbnailPreviewPath = File.Exists(outPath) ? outPath : null;
            if (prev is not null && prev != ThumbnailPreviewPath) { try { File.Delete(prev); } catch { } }
        }
        catch (OperationCanceledException) { }
        catch { /* プレビュー生成失敗は無視（サムネは任意要素） */ }
    }
}
