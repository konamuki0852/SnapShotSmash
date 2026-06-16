using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

public partial class ShortFormEditorViewModel : ObservableObject
{
    private readonly VideoCutterService _cutter = new();
    private readonly ShortFormRenderService _render = new();
    private readonly OcrService _ocr = new();

    public ShortFormEditorViewModel(string filePath)
    {
        FilePath = filePath;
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

    private static TextLine CloneLine(TextLine x) => new()
    {
        Text = x.Text, FontFamily = x.FontFamily, FontSize = x.FontSize, Color = x.Color,
        StrokeColor = x.StrokeColor, StrokeThickness = x.StrokeThickness,
        Stroke2Color = x.Stroke2Color, Stroke2Thickness = x.Stroke2Thickness,
        OffsetX = x.OffsetX, OffsetY = x.OffsetY
    };

    private void ApplySettings(ShortFormSettings s)
    {
        SelectedPreset = PresetCatalog.Get(s.Preset); // ApplyPresetで既定値→以下で上書き
        StatusBarH = s.StatusBarH; TopControlsH = s.TopControlsH; TitleH = s.TitleH; BottomControlsH = s.BottomControlsH;
        TitleBandColor = s.TitleBandColor; CommentBandColor = s.CommentBandColor;
        CommentEnabled = s.CommentEnabled; MatchupEnabled = s.MatchupEnabled;
        Fps = s.Fps; UseGpu = s.UseGpu;

        TitleLines.Clear();
        foreach (var l in s.TitleLines) TitleLines.Add(CloneLine(l));
        if (TitleLines.Count == 0) TitleLines.Add(new TextLine { Text = "" });

        CommentLines.Clear();
        foreach (var l in s.CommentLines) CommentLines.Add(CloneLine(l));
        if (CommentLines.Count == 0) CommentLines.Add(new TextLine { Text = "", FontSize = 44 });

        BgmVolume = s.BgmVolume; OrigVolume = s.OrigVolume;
        BgmFadeIn = s.BgmFadeIn; BgmFadeOut = s.BgmFadeOut; BgmLoop = s.BgmLoop;
        if (!string.IsNullOrEmpty(s.BgmPath) && File.Exists(s.BgmPath))
        {
            BgmPath = s.BgmPath; BgmInSec = s.BgmInSec; BgmOutSec = s.BgmOutSec; BgmDuration = s.BgmOutSec;
        }
    }

    /// <summary>現在の全パラメータ（時間トリミングを除く）をDTOにまとめる。</summary>
    private ShortFormSettings BuildSettings() => new()
    {
        HasData = true,
        Preset = SelectedPreset.Preset,
        StatusBarH = StatusBarH, TopControlsH = TopControlsH, TitleH = TitleH, BottomControlsH = BottomControlsH,
        TitleBandColor = TitleBandColor, CommentBandColor = CommentBandColor,
        CommentEnabled = CommentEnabled, MatchupEnabled = MatchupEnabled,
        Fps = Fps, UseGpu = UseGpu,
        TitleLines = TitleLines.Select(CloneLine).ToList(),
        CommentLines = CommentLines.Select(CloneLine).ToList(),
        BgmPath = BgmPath, BgmInSec = BgmInSec, BgmOutSec = BgmOutSec,
        BgmVolume = BgmVolume, OrigVolume = OrigVolume,
        BgmFadeIn = BgmFadeIn, BgmFadeOut = BgmFadeOut, BgmLoop = BgmLoop
    };

    /// <summary>時間トリミング以外の設定を保存する（ウィンドウを閉じるときに呼ぶ）</summary>
    public void SaveSettings()
    {
        AppSettings.Instance.ShortForm = BuildSettings();
        AppSettings.Instance.Save();
    }

    // ===== 名前付きプリセット（全パラメータをファイルに保存/読込） =====
    private static string PresetDir()
    {
        var last = AppSettings.ExistingOrNull(AppSettings.Instance.LastShortPresetFolder);
        if (last is not null) return last;
        var def = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmashSnapShot", "presets");
        Directory.CreateDirectory(def);
        return def;
    }

    [RelayCommand]
    private void SavePreset()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "ショート設定プリセットを保存",
            Filter = "ショート設定 (*.json)|*.json",
            FileName = "myshort.json",
            InitialDirectory = PresetDir()
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(
                BuildSettings(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dialog.FileName, json);
            RememberPresetFolder(dialog.FileName);
            ShowToast("プリセットを保存しました");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"保存に失敗しました: {ex.Message}", "プリセット保存",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void LoadPreset()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "ショート設定プリセットを読み込み",
            Filter = "ショート設定 (*.json)|*.json",
            InitialDirectory = PresetDir()
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var s = System.Text.Json.JsonSerializer.Deserialize<ShortFormSettings>(File.ReadAllText(dialog.FileName));
            if (s is null) throw new InvalidOperationException("内容を読み取れませんでした。");
            ApplySettings(s);
            RememberPresetFolder(dialog.FileName);
            ShowToast("プリセットを読み込みました");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"読み込みに失敗しました: {ex.Message}", "プリセット読込",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    private static void RememberPresetFolder(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(dir)) return;
        AppSettings.Instance.LastShortPresetFolder = dir;
        AppSettings.Instance.Save();
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);
    public IReadOnlyList<string> FontFamilies { get; }

    /// <summary>このウィンドウ用の一時フォルダ（対戦カード・サムネイル画像を置く）</summary>
    private static string TempDir
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", "shortform");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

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
        TrimStart = 0;
        // 既定の残す範囲はプラットフォーム最長尺（総尺が短ければ総尺）
        TrimEnd = Math.Min(TotalDuration, MaxDurationSec);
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
        await DetectFightersAsync();
    }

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

    /// <summary>出力設定を既定（30fps・GPU有効）に戻す。</summary>
    [RelayCommand]
    private void ResetOutput()
    {
        Fps = 30;
        UseGpu = true;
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

    /// <summary>一時ファイルを片付ける（ウィンドウを閉じるときに呼ぶ）</summary>
    public void CleanupTemp()
    {
        _thumbCts?.Cancel();
        foreach (var p in new[] { MatchupCardPath, ThumbnailPreviewPath })
        {
            try { if (p is not null && File.Exists(p)) File.Delete(p); } catch { }
        }
        try { Directory.Delete(Path.Combine(TempDir, "ocrdebug"), true); } catch { }
    }

    // ===== タイトル（複数行。行ごとに色/フォント/サイズ/縁取りを指定可。帯色は共通） =====
    public ObservableCollection<TextLine> TitleLines { get; } = new();
    [ObservableProperty] private string titleBandColor = "000000";

    [RelayCommand]
    private void AddTitleLine() => TitleLines.Add(new TextLine { Text = "" });

    [RelayCommand]
    private void RemoveTitleLine(TextLine line)
    {
        if (TitleLines.Count > 1) TitleLines.Remove(line);
    }

    // ===== コメント（複数行。タイトルと同様。帯色・表示有無は共通） =====
    [ObservableProperty] private bool commentEnabled;
    [ObservableProperty] private string commentBandColor = "000000";
    public ObservableCollection<TextLine> CommentLines { get; } = new();

    [RelayCommand]
    private void AddCommentLine() => CommentLines.Add(new TextLine { Text = "", FontSize = 44 });

    [RelayCommand]
    private void RemoveCommentLine(TextLine line)
    {
        if (CommentLines.Count > 1) CommentLines.Remove(line);
    }

    // ===== 中間カット =====
    public ObservableCollection<RemoveRange> RemoveRanges { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultDurationText))]
    private double totalDuration;

    // 残す範囲（頭/末尾トリミング）。TrimRangeBarのドラッグで変更される
    [ObservableProperty] private double trimStart;
    [ObservableProperty] private double trimEnd; // 0 は「末尾まで」を意味する（Init後に総尺へ設定）

    partial void OnTrimStartChanged(double value) => RecomputeDuration();
    partial void OnTrimEndChanged(double value) => RecomputeDuration();

    /// <summary>有効な残す範囲の下限/上限（クランプ済み）</summary>
    private (double Lo, double Hi) EffectiveBounds()
    {
        var total = TotalDuration;
        if (total <= 0) return (0, 0);
        var lo = Math.Clamp(TrimStart, 0, total);
        var hi = TrimEnd <= 0 ? total : Math.Clamp(TrimEnd, 0, total);
        if (hi < lo) (lo, hi) = (hi, lo);
        return (lo, hi);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultDurationText))]
    [NotifyPropertyChangedFor(nameof(OverLimit))]
    [NotifyPropertyChangedFor(nameof(OverLimitText))]
    private double resultDuration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingText))]
    private double? pendingStart;

    public string PendingText => PendingStart is double s
        ? $"削除開始: {(int)s / 60}:{s % 60:00.0} → 「ここまで削除」で即トリミング"
        : "「削除開始」で起点を指定 → 終了位置で「ここまで削除」";

    public bool OverLimit => ResultDuration > MaxDurationSec;
    public string OverLimitText =>
        $"⚠ {SelectedPreset.DisplayName}の上限 {MaxDurationSec:F0}秒 を超えています（現在 {ResultDuration:F0}秒）。中間カットで短くしてください。";

    public string ResultDurationText =>
        $"書き出し後の長さ: {(int)ResultDuration / 60}分{(int)ResultDuration % 60:00}秒（{ResultDuration:F1}秒）";

    private void RangeChanged(object? sender, PropertyChangedEventArgs e) => RecomputeDuration();

    // 中間カットのundo/redo（戻る/やり直し）
    private readonly Stack<List<(double, double)>> _undo = new();
    private readonly Stack<List<(double, double)>> _redo = new();

    private List<(double, double)> Snapshot() => RemoveRanges.Select(r => (r.Start, r.End)).ToList();

    private void Restore(List<(double, double)> snap)
    {
        RemoveRanges.Clear();
        foreach (var (s, e) in snap) RemoveRanges.Add(new RemoveRange(s, e));
    }

    private void PushUndo()
    {
        _undo.Push(Snapshot());
        _redo.Clear();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>削除区間の起点を現在位置に設定する</summary>
    public void MarkRemoveStart(double sec) => PendingStart = sec;

    /// <summary>
    /// 現在位置を終点として削除区間を即座に確定する（他画面のカットと同様、即トリミング）。
    /// 起点未設定なら何もしない。
    /// </summary>
    public void MarkRemoveEndAndApply(double sec)
    {
        if (PendingStart is not double s) return;
        var lo = Math.Min(s, sec);
        var hi = Math.Max(s, sec);
        PendingStart = null;
        if (hi - lo < 0.1) return;
        PushUndo();
        RemoveRanges.Add(new RemoveRange(lo, hi)); // 追加で即 ResultDuration とシークバー表示が更新される
    }

    [RelayCommand]
    private void DeleteRange(RemoveRange range)
    {
        PushUndo();
        RemoveRanges.Remove(range);
    }

    private bool CanUndo() => _undo.Count > 0;
    private bool CanRedo() => _redo.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        _redo.Push(Snapshot());
        Restore(_undo.Pop());
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        _undo.Push(Snapshot());
        Restore(_redo.Pop());
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// プレビュー再生位置の補正先を返す（残す範囲のみ連続再生するため）。
    /// 残す範囲内なら null（そのまま再生）、手前のギャップなら次の残す範囲の先頭、
    /// 最後の残す範囲を越えたら double.PositiveInfinity（再生終了）。
    /// </summary>
    public double? ResolvePlaybackPosition(double pos)
    {
        var keep = ComputeKeepRanges();
        if (keep.Count == 0) return null;
        const double eps = 0.02;
        foreach (var (s, e) in keep)
        {
            if (pos < s - eps) return s;     // 手前のギャップ → この残す範囲の先頭へ
            if (pos <= e + eps) return null; // 残す範囲内 → そのまま再生
        }
        return double.PositiveInfinity;      // 末尾を越えた → 終了
    }

    private List<(double Start, double End)> ComputeKeepRanges()
    {
        var (lo, hi) = EffectiveBounds();
        if (hi - lo <= 0.05) return new() { (lo, lo) };

        // 中間カット(除去区間)を残す範囲[lo,hi]内にクランプ
        var removes = RemoveRanges
            .Select(r => (Start: Math.Clamp(Math.Min(r.Start, r.End), lo, hi),
                          End: Math.Clamp(Math.Max(r.Start, r.End), lo, hi)))
            .Where(r => r.End - r.Start > 0.05)
            .OrderBy(r => r.Start)
            .ToList();

        // 重なりをマージ
        var merged = new List<(double Start, double End)>();
        foreach (var r in removes)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, r.End));
            else
                merged.Add(r);
        }

        // [lo,hi] から除去区間を引いた補集合 = 残す区間
        var keep = new List<(double, double)>();
        double cursor = lo;
        foreach (var r in merged)
        {
            if (r.Start - cursor > 0.05) keep.Add((cursor, r.Start));
            cursor = r.End;
        }
        if (hi - cursor > 0.05) keep.Add((cursor, hi));
        if (keep.Count == 0) keep.Add((lo, hi));
        return keep;
    }

    private void RecomputeDuration() =>
        ResultDuration = ComputeKeepRanges().Sum(r => r.Item2 - r.Item1);

    // ===== BGM =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BgmEnabled))]
    [NotifyPropertyChangedFor(nameof(BgmFileName))]
    private string? bgmPath;

    public bool BgmEnabled => !string.IsNullOrEmpty(BgmPath);
    public string BgmFileName => BgmPath is null ? "（未設定）" : Path.GetFileName(BgmPath);

    [ObservableProperty] private double bgmInSec;
    [ObservableProperty] private double bgmOutSec = 60;
    [ObservableProperty] private double bgmDuration;

    // BGMの開始(IN)は終了(OUT)より前に保つ（IN>=OUTだと区間が空になり不正）
    private const double BgmMinGap = 0.1;

    partial void OnBgmInSecChanged(double value)
    {
        if (BgmOutSec > 0 && value > BgmOutSec - BgmMinGap)
            BgmInSec = Math.Max(0, BgmOutSec - BgmMinGap);
    }

    partial void OnBgmOutSecChanged(double value)
    {
        if (value < BgmInSec + BgmMinGap)
            BgmOutSec = BgmInSec + BgmMinGap;
    }
    [ObservableProperty] private double bgmVolume = 0.6;
    [ObservableProperty] private double origVolume = 1.0;
    [ObservableProperty] private double bgmFadeIn = 0;
    [ObservableProperty] private double bgmFadeOut = 1.0;
    [ObservableProperty] private bool bgmLoop;

    [RelayCommand]
    private async Task SelectBgmAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "BGMファイルを選択",
            Filter = "音声ファイル|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg",
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastBgmFolder) ?? ""
        };
        if (dialog.ShowDialog() != true) return;

        BgmPath = dialog.FileName;
        var dir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrEmpty(dir))
        {
            AppSettings.Instance.LastBgmFolder = dir;
            AppSettings.Instance.Save();
        }
        BgmDuration = await _cutter.GetDurationAsync(dialog.FileName);
        BgmInSec = 0;
        BgmOutSec = BgmDuration > 0 ? BgmDuration : 60;
    }

    [RelayCommand]
    private void ClearBgm()
    {
        BgmPath = null;
        BgmDuration = 0;
    }

    // ===== 出力 =====
    public IReadOnlyList<int> FpsOptions { get; } = new[] { 30, 60 };
    [ObservableProperty] private int fps = 30;
    [ObservableProperty] private bool useGpu = true;

    // ===== 書き出し =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotExporting))]
    private bool isExporting;

    public bool NotExporting => !IsExporting;

    [ObservableProperty] private int exportProgress;
    [ObservableProperty] private string statusMessage = "";
    [ObservableProperty] private string? resultPath;

    /// <summary>保存先を選ぶ（検証＋ダイアログ）。キャンセル/不正ならnull。</summary>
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
        StatusMessage = "キャンセルしています...";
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
