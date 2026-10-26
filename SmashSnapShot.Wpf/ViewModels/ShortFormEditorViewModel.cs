using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// ショート動画化エディタのViewModel。責務ごとに <c>partial</c> で分割している:
/// <list type="bullet">
///   <item><c>.Settings</c> — 設定の永続化・名前付きプリセットの保存/読込</item>
///   <item><c>.Layout</c> — プリセット選択・6行レイアウト・対戦カード・サムネイル</item>
///   <item><c>.Text</c> — タイトル/コメントの複数行</item>
///   <item><c>.Trim</c> — 残す範囲のトリミング・中間カット・戻る/やり直し</item>
///   <item><c>.Bgm</c> — BGM</item>
///   <item><c>.Tags</c> — 対戦カードOCRによるツイート用タグ</item>
///   <item><c>.Export</c> — 出力設定・書き出し（レンダリング）</item>
/// </list>
/// 本ファイルは初期化・フォント選択・トースト通知・一時ファイル後始末など全体の土台を担う。
/// </summary>
public partial class ShortFormEditorViewModel : ObservableObject
{
    private readonly VideoCutterService _cutter = new();
    private readonly OcrService _ocr = new();
    private readonly bool _detectFighters;

    public ShortFormEditorViewModel(string filePath)
        : this(filePath, detectFighters: true)
    {
    }

    /// <param name="filePath">編集する動画。</param>
    /// <param name="detectFighters">対戦カードからキャラ名を推定してタグを作るか（試合情報でキャラが分かっていれば不要）。</param>
    protected ShortFormEditorViewModel(string filePath, bool detectFighters)
    {
        FilePath = filePath;
        _detectFighters = detectFighters;
        _toastTimer.Tick += (_, _) => { Toast = ""; _toastTimer.Stop(); };
        RemoveRanges.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (RemoveRange r in e.NewItems)
                    r.PropertyChanged += RangeChanged;
            RecomputeDuration();
        };
        FontFamilies = System.Windows.Media.Fonts.SystemFontFamilies
            .Select(f => f.Source).OrderBy(s => s).ToList();
        FontsView = System.Windows.Data.CollectionViewSource.GetDefaultView(FontFamilies);
        FontsView.Filter = FontPredicate;
        LoadPersistedOrDefaults();
        _ = InitAsync();
    }

    private void LoadPersistedOrDefaults()
    {
        var s = AppSettings.Instance.ShortForm;
        if (s.HasData)
        {
            ApplySettings(s);
            return;
        }
        TitleLines.Add(new TextLine { Text = "" });
        CommentLines.Add(new TextLine { Text = "", FontSize = 44 });
        ApplyPreset(ShortFormPreset.YouTubeShorts);
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);
    public IReadOnlyList<string> FontFamilies { get; }

    /// <summary>このウィンドウ用の一時フォルダ（対戦カード・サムネイル画像を置く）</summary>
    private static string TempDir => AppPaths.EnsureShortFormTempDir();

    /// <summary>フォント選択用の絞り込み付きビュー（全フォント選択で共有）</summary>
    public System.ComponentModel.ICollectionView FontsView { get; }

    [ObservableProperty] private string fontFilter = "";

    partial void OnFontFilterChanged(string value) => FontsView.Refresh();

    private bool FontPredicate(object o)
    {
        var s = (string)o;
        var matches = string.IsNullOrWhiteSpace(FontFilter)
                      || s.Contains(FontFilter.Trim(), StringComparison.OrdinalIgnoreCase);
        if (matches) return true;
        // 使用中のフォントは隠さない（選択が消えるのを防ぐ）
        return TitleLines.Any(l => l.FontFamily == s) || CommentLines.Any(l => l.FontFamily == s);
    }

    private async Task InitAsync()
    {
        TotalDuration = await _cutter.GetDurationAsync(FilePath);
        // 残す範囲の始点は対戦カードの地点（VS画面＝冒頭3秒付近）に合わせる
        TrimStart = Math.Clamp(VideoCutterService.MatchupTimeFor(TotalDuration), 0, Math.Max(0, TotalDuration));
        // 既定の残す範囲はそこからプラットフォーム最長尺（総尺が短ければ総尺）
        TrimEnd = Math.Min(TotalDuration, TrimStart + MaxDurationSec);
        var (w, h) = await _cutter.GetVideoSizeAsync(FilePath);
        if (w > 0 && h > 0)
        {
            var scaled = (int)Math.Round(PresetCatalog.CanvasWidth * (double)h / w);
            VideoPixelHeight = scaled - (scaled % 2); // 偶数化（FFmpegの-2に合わせる）
        }
        RecomputeDuration();

        // 復元したBGMの実尺を取得（スライダー上限の補正）
        if (BgmEnabled && BgmPath is not null)
        {
            var d = await _cutter.GetDurationAsync(BgmPath);
            if (d > 0) BgmDuration = d;
        }

        // 対戦カード（3秒フレーム上半分）のPNGを一時フォルダに生成
        try
        {
            var path = Path.Combine(TempDir, $"matchup_{Guid.NewGuid():N}.png");
            await _cutter.CreateMatchupCardAsync(FilePath, path);
            if (File.Exists(path)) MatchupCardPath = path;
        }
        catch { /* 対戦カードは任意要素のため失敗しても続行 */ }

        // サムネイル位置の既定は冒頭付近（対戦キャラが映る3秒地点）。プレビューも生成される。
        ThumbnailTime = TotalDuration > 0 ? Math.Min(TotalDuration, 3) : 0;

        // 対戦カードからキャラ名を推定してツイート用タグを生成
        if (_detectFighters)
        {
            await DetectFightersAsync();
        }
    }

    // ===== 通知トースト（非ブロッキング・数秒で自動的に消える） =====
    [ObservableProperty] private string toast = "";
    private readonly System.Windows.Threading.DispatcherTimer _toastTimer =
        new() { Interval = TimeSpan.FromSeconds(2.5) };

    /// <summary>成功などの一時的な通知を表示する（一定時間で自動クリア）。</summary>
    public void ShowToast(string message)
    {
        Toast = message;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>一時ファイルを片付ける（ウィンドウを閉じるときに呼ぶ）</summary>
    public void CleanupTemp()
    {
        _thumbCts?.Cancel();
        foreach (var p in new[] { MatchupCardPath, ThumbnailPreviewPath })
        {
            try { if (p is not null && File.Exists(p)) File.Delete(p); } catch { }
        }
        try { Directory.Delete(Path.Combine(TempDir, "ocrdebug"), true); } catch { }
        try { Directory.Delete(Path.Combine(TempDir, "ocrframes"), true); } catch { }
    }
}
