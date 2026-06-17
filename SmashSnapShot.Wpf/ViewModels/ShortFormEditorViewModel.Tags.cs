using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 対戦カードのOCRからキャラ名を推定してツイート用タグを生成する。
public partial class ShortFormEditorViewModel
{
    // ===== ツイート用タグ =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportFileNamePreview))]
    private string tweetTags = "#スマブラSP #(自キャラ) #(相手キャラ)";
    [ObservableProperty] private string tagStatus = "";

    private async Task DetectFightersAsync()
    {
        if (MatchupCardPath is null || !File.Exists(MatchupCardPath))
        {
            TagStatus = "対戦カード画像がありません。";
            return;
        }
        if (!OcrService.IsAvailable)
        {
            TagStatus = "OCRが使えません。設定→時刻と言語→言語と地域→日本語→言語オプションで「OCR（光学式文字認識）」を追加してください。";
            return;
        }
        try
        {
            var (left, right, raw, _) = await _ocr.DetectFightersAsync(MatchupCardPath);
            var jl = FighterNames.ToJapaneseFromTokens(left);
            var jr = FighterNames.ToJapaneseFromTokens(right);
            string Tag(string? n) => string.IsNullOrWhiteSpace(n) ? "(キャラ)" : n;
            TweetTags = $"#スマブラSP #{Tag(jl)} #{Tag(jr)}";

            var oneLine = string.Join(" / ", (raw ?? "").Split('\n', '\r')
                .Select(s => s.Trim()).Where(s => s.Length > 0));
            if (oneLine.Length > 120) oneLine = oneLine[..120] + "…";
            TagStatus = string.IsNullOrWhiteSpace(oneLine)
                ? "文字を読み取れませんでした（対戦カードに名前が写っているか確認）。"
                : $"OCR読み取り: {oneLine}";
        }
        catch (Exception ex)
        {
            AppLog.Error("DetectFighters", ex);
            TagStatus = $"推定に失敗: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RedetectTags() => await DetectFightersAsync();

    /// <summary>
    /// OCRの前処理（名前バンドの元画像・白文字2値化後）を一時生成して、確認用の画像一覧を返す。
    /// </summary>
    public async Task<IReadOnlyList<OcrDebugImage>> BuildOcrDebugAsync()
    {
        if (MatchupCardPath is null || !File.Exists(MatchupCardPath) || !OcrService.IsAvailable)
            return Array.Empty<OcrDebugImage>();
        var dir = Path.Combine(TempDir, "ocrdebug");
        var (_, _, _, debug) = await _ocr.DetectFightersAsync(MatchupCardPath, dir);
        return debug;
    }

    [RelayCommand]
    private void CopyTags()
    {
        try { System.Windows.Clipboard.SetText(TweetTags ?? ""); ShowToast("タグをコピーしました"); } catch { }
    }
}
