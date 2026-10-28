using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// 取り込み結果の確認（SCR-15）の ViewModel。録画全体の帯（表示範囲・選択範囲）と試合カードで、保存する試合と試合情報を確かめ、
/// 保存の計画（同名・容量の確認）を経て保存ジョブを投入する（PRC-04〜06・16）。確認中の内容は取り込み行が持ち続ける。
/// </summary>
public sealed partial class ReviewPageViewModel : ObservableObject
{
    /// <summary>ズームの最小の表示範囲（秒）。</summary>
    public const double MinViewSeconds = 60;

    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private IReadOnlyList<string>? _fighterChoices;

    public ReviewPageViewModel(AppHost host, ShellViewModel shell, ImportItemViewModel item)
    {
        _host = host;
        _shell = shell;
        Item = item;
        Analysis = item.Analysis ?? throw new InvalidOperationException("解析結果の無い録画は確認できません。");
        Segments = [.. Analysis.Segments.Select(s => new ReviewSegmentViewModel(s, s.IsMatch))];
        foreach (var segment in Segments)
        {
            segment.PropertyChanged += OnSegmentChanged;
        }

        TotalSeconds = Math.Max(Analysis.Recording.DurationSec ?? 0, Segments.Count > 0 ? Segments[^1].Segment.EndSec : 0);
        viewEnd = TotalSeconds;
        selectionStart = 0; // 開いたときは録画全体の試合を見せる（前の方の試合を見落とさない）
        selectionEnd = TotalSeconds;
        FreeSpace = DefaultFreeSpace;
        PickFolder = DefaultPickFolder;
        CreateSave = (analysis, items) => new SaveMatchesJob(analysis, items, _host.Matches!).RunAsync;
        OnShown();
    }

    /// <summary>試合を見たいとき（カードのクリック。画面がプレビューを開く）。</summary>
    public event EventHandler<ReviewSegmentViewModel>? PreviewRequested;

    public ImportItemViewModel Item { get; }

    public AnalysisResult Analysis { get; }

    /// <summary>区間（時刻順。試合と試合以外）。</summary>
    public IReadOnlyList<ReviewSegmentViewModel> Segments { get; }

    public string FileName => Item.FileName;

    /// <summary>録画の要約（「3:12:40 ・ 試合 52 ・ 試合以外 52（待機・キャラ選択）」）。</summary>
    public string RecordingSummary =>
        $"{ImportDisplay.Duration(TotalSeconds)} ・ 試合 {Segments.Count(s => s.IsMatch)} ・ 試合以外 {Segments.Count(s => !s.IsMatch)}（待機・キャラ選択）";

    /// <summary>保存先のフォルダの空き容量を調べる（分からなければ null）。テストでは差し替える。</summary>
    internal Func<string, long?> FreeSpace { get; set; }

    /// <summary>「保存のたびに保存先を確認する」のときのフォルダ選択（取り消しは null）。テストでは差し替える。</summary>
    internal Func<string, string?> PickFolder { get; set; }

    /// <summary>保存ジョブの本体を作る。テストでは偽の本体に差し替える。</summary>
    internal Func<AnalysisResult, IReadOnlyList<SaveItem>, Func<JobContext, Task<object?>>> CreateSave { get; set; }

    /// <summary>このページを開いたとき（保存し終えた試合を映す）。</summary>
    public void OnShown()
    {
        foreach (var segment in Segments)
        {
            if (Item.SavedSegmentIndices.Contains(segment.Segment.Index))
            {
                segment.IsSaved = true;
                segment.IsSelected = true;
                segment.IsEditing = false;
            }
        }

        RefreshVisible();
        RefreshSummary();
    }

    // ---- 録画全体の帯（SCR-15-I02〜I05） ----

    public double TotalSeconds { get; }

    [ObservableProperty]
    private double viewStart;

    [ObservableProperty]
    private double viewEnd;

    [ObservableProperty]
    private double selectionStart;

    [ObservableProperty]
    private double selectionEnd;

    /// <summary>帯の描き直しの合図（勝敗を直したとき等に増える）。</summary>
    [ObservableProperty]
    private int timelineVersion;

    /// <summary>帯でクリックした区間（カードの格子でそこへ移る）。</summary>
    [ObservableProperty]
    private ReviewSegmentViewModel? focusedSegment;

    partial void OnSelectionStartChanged(double value) => RefreshVisible();

    partial void OnSelectionEndChanged(double value) => RefreshVisible();

    /// <summary>帯のドラッグで選択範囲を決める。</summary>
    public void SetSelection(double startSec, double endSec)
    {
        var (start, end) = startSec <= endSec ? (startSec, endSec) : (endSec, startSec);
        SelectionStart = Math.Clamp(start, 0, TotalSeconds);
        SelectionEnd = Math.Clamp(end, 0, TotalSeconds);
    }

    /// <summary>帯で区間をクリックした。選択範囲の外なら、同じ長さのまま範囲をその区間へ動かす。</summary>
    [RelayCommand]
    public void FocusSegment(ReviewSegmentViewModel segment)
    {
        var s = segment.Segment;
        if (s.EndSec <= SelectionStart || s.StartSec >= SelectionEnd)
        {
            var length = Math.Max(SelectionEnd - SelectionStart, s.DurationSec);
            var start = Math.Clamp(s.StartSec - ((length - s.DurationSec) / 2), 0, Math.Max(0, TotalSeconds - length));
            SetSelection(start, start + length);
        }

        if (!segment.IsMatch)
        {
            ShowNonMatches = true;
        }

        FocusedSegment = segment;
    }

    [RelayCommand]
    private void ZoomIn() => Zoom(0.5);

    [RelayCommand]
    private void ZoomOut() => Zoom(2);

    // 選択範囲の中央を中心に表示範囲を縮める・広げる（録画の外にははみ出さない）。
    private void Zoom(double factor)
    {
        var length = Math.Clamp((ViewEnd - ViewStart) * factor, Math.Min(MinViewSeconds, TotalSeconds), TotalSeconds);
        var center = (SelectionStart + SelectionEnd) / 2;
        var start = Math.Clamp(center - (length / 2), 0, Math.Max(0, TotalSeconds - length));
        ViewStart = start;
        ViewEnd = start + length;
    }

    // ---- 試合カード（SCR-15-I06〜I11） ----

    /// <summary>試合以外の区間もカードに出す（出すと保存対象に加えられる）。</summary>
    [ObservableProperty]
    private bool showNonMatches;

    partial void OnShowNonMatchesChanged(bool value) => RefreshVisible();

    /// <summary>選択範囲のカード。</summary>
    public ObservableCollection<ReviewSegmentViewModel> VisibleSegments { get; } = [];

    /// <summary>カードの見出しの補足（「#041〜#052 ・ チェックを外した試合は保存しません ・ クリックで再生」）。</summary>
    public string RangeText
    {
        get
        {
            var numbers = VisibleSegments.Select(s => s.Segment.MatchNo).OfType<int>().ToList();
            var range = numbers.Count == 0 ? "試合なし" : $"#{numbers.Min():000}〜#{numbers.Max():000}";
            return $"{range} ・ チェックを外した試合は保存しません ・ クリックで再生";
        }
    }

    public string SelectAllText => $"すべてチェック（{SelectableSegments.Count()}）";

    /// <summary>キャラ名の候補（正式名）。</summary>
    public IReadOnlyList<string> FighterChoices => _fighterChoices ??=
        [.. FighterNames.GetEffectiveEntries().Select(e => e.Value).Distinct().Order(StringComparer.CurrentCulture)];

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var segment in SelectableSegments)
        {
            segment.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearAll()
    {
        foreach (var segment in Segments.Where(s => !s.IsSaved))
        {
            segment.IsSelected = false;
        }
    }

    [RelayCommand]
    private void Preview(ReviewSegmentViewModel segment) => PreviewRequested?.Invoke(this, segment);

    /// <summary>自分キャラを録画内のすべての試合で直す（同じキャラで続けて対戦した録画向け）。</summary>
    [RelayCommand]
    private void ApplyMyFighterToAll(string? fighter)
    {
        if (string.IsNullOrWhiteSpace(fighter))
        {
            return;
        }

        foreach (var segment in Segments.Where(s => s.IsMatch && !s.IsSaved))
        {
            segment.MyFighter = fighter.Trim();
        }
    }

    // 「すべて選択」の対象（録画全体。試合以外は表示しているときだけ）。
    private IEnumerable<ReviewSegmentViewModel> SelectableSegments => Segments.Where(s => !s.IsSaved && (s.IsMatch || ShowNonMatches));

    private void RefreshVisible()
    {
        VisibleSegments.Clear();
        foreach (var segment in Segments.Where(s => (s.IsMatch || ShowNonMatches)
            && s.Segment.EndSec > SelectionStart && s.Segment.StartSec < SelectionEnd))
        {
            VisibleSegments.Add(segment);
        }

        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(SelectAllText));
    }

    // ---- 保存の要約（SCR-15-I12〜I17） ----

    private IEnumerable<ReviewSegmentViewModel> Chosen => Segments.Where(s => s.IsSelected && !s.IsSaved);

    public int SelectedCount => Chosen.Count();

    public int SelectedWins => Chosen.Count(s => s.Outcome == MatchOutcome.Win);

    public int SelectedLosses => Chosen.Count(s => s.Outcome == MatchOutcome.Lose);

    public int SelectedUnknown => SelectedCount - SelectedWins - SelectedLosses;

    public int SavedCount => Segments.Count(s => s.IsSaved);

    public string SaveButtonText => $"{SelectedCount} 試合を保存";

    public bool CanSave => SelectedCount > 0 && !Chosen.Any(s => s.HasGspError);

    /// <summary>保存先（録画日から決まるフォルダ。保存のたびに選ぶ設定ならその旨）。</summary>
    public string SaveFolderText => _host.Settings.AskSaveFolderEveryTime
        ? "保存のたびに選ぶ"
        : string.IsNullOrWhiteSpace(_host.Settings.SaveRoot)
            ? "未設定"
            : SavePathRule.FolderFor(_host.Settings.SaveRoot!, SaveKind.Cut, Analysis.Recording.RecordedAt);

    /// <summary>保存先の表示（長ければ末尾の「カット\年\月\日」が見えるよう先頭を省く）。</summary>
    public string SaveFolderShortText
    {
        get
        {
            var full = SaveFolderText;
            if (full.Length <= 30)
            {
                return full;
            }

            var parts = full.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length <= 4 ? full : "…" + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, parts[^4..]);
        }
    }

    private List<ReviewSegmentViewModel> GspMissing => [.. Chosen.Where(s => s.IsMatch && s.GspLabel == "—")];

    private List<ReviewSegmentViewModel> OutcomeMissing => [.. Chosen.Where(s => s.IsMatch && s.Outcome is null or MatchOutcome.Unknown)];

    private List<ReviewSegmentViewModel> OpponentMissing => [.. Chosen.Where(s => s.IsMatch && s.OpponentLabel == "—")];

    private List<ReviewSegmentViewModel> MyFighterMissing => [.. Chosen.Where(s => s.IsMatch && string.IsNullOrWhiteSpace(s.MyFighter))];

    public string GspStatusText => Status(GspMissing, "自動で付与 ✓", "読めず");

    public bool IsGspComplete => GspMissing.Count == 0;

    public string OutcomeStatusText => Status(OutcomeMissing, "自動で付与 ✓", "判定できず");

    public bool IsOutcomeComplete => OutcomeMissing.Count == 0;

    public string OpponentStatusText => Status(OpponentMissing, "自動で判定 ✓", "判定できず");

    public bool IsOpponentComplete => OpponentMissing.Count == 0;

    public string MyFighterStatusText => Status(MyFighterMissing, "自動で判定 ✓", "判定できず");

    public bool IsMyFighterComplete => MyFighterMissing.Count == 0;

    /// <summary>ファイル名の例（最初に保存する試合）。</summary>
    public string FileNameExample
    {
        get
        {
            var first = Chosen.FirstOrDefault() ?? Segments.FirstOrDefault(s => s.IsMatch);
            if (first is null)
            {
                return "";
            }

            var numbered = SavePlanner.WithSaveNumbers(Analysis, [first.Segment])[0];
            var info = first.Info;
            return FileNameBuilder.Build(_host.Settings.FileNamePattern, Analysis.Recording.Name, numbered.MatchNo ?? 0, info.Gsp, info.Outcome);
        }
    }

    // 「n 試合は判定できず（#002・#005 ほか）」。どの試合を直せばよいか分かるよう番号を 3 件まで添える
    private static string Status(IReadOnlyList<ReviewSegmentViewModel> missing, string ok, string ng) => missing.Count == 0
        ? ok
        : $"{missing.Count} 試合は{ng}（{string.Join("・", missing.Take(3).Select(s => s.NumberText))}{(missing.Count > 3 ? " ほか" : "")}）";

    private void OnSegmentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReviewSegmentViewModel.Outcome) or nameof(ReviewSegmentViewModel.IsSelected))
        {
            TimelineVersion++;
        }

        if (e.PropertyName is nameof(ReviewSegmentViewModel.IsSelected) or nameof(ReviewSegmentViewModel.Outcome)
            or nameof(ReviewSegmentViewModel.GspText) or nameof(ReviewSegmentViewModel.OpponentFighter)
            or nameof(ReviewSegmentViewModel.MyFighter) or nameof(ReviewSegmentViewModel.IsSaved))
        {
            RefreshSummary();
        }
    }

    private void RefreshSummary()
    {
        foreach (var name in new[]
        {
            nameof(SelectedCount), nameof(SelectedWins), nameof(SelectedLosses), nameof(SelectedUnknown), nameof(SavedCount),
            nameof(SaveButtonText), nameof(CanSave), nameof(GspStatusText), nameof(OutcomeStatusText), nameof(OpponentStatusText),
            nameof(FileNameExample), nameof(SaveFolderText), nameof(SaveFolderShortText), nameof(SelectAllText),
            nameof(IsGspComplete), nameof(IsOutcomeComplete), nameof(IsOpponentComplete),
            nameof(MyFighterStatusText), nameof(IsMyFighterComplete),
        })
        {
            OnPropertyChanged(name);
        }

        SaveCommand.NotifyCanExecuteChanged();
    }

    // ---- 確認（同名ファイル・容量・解析し直し） ----

    /// <summary>表示中の確認。</summary>
    [ObservableProperty]
    private Prompt? prompt;

    [RelayCommand]
    private void AnswerPrompt(string? key)
    {
        var current = Prompt;
        Prompt = null;
        current?.Choose(key);
    }

    private Task<string?> AskAsync(Prompt value)
    {
        Prompt = value;
        return value.Answer;
    }

    // ---- 操作 ----

    [RelayCommand]
    private void Back() => _shell.NavigateCommand.Execute(ShellPage.Import);

    [RelayCommand]
    private void OpenSaveSettings() => _shell.NavigateCommand.Execute(ShellPage.Settings);

    /// <summary>「N 試合を保存」: 計画を作り、同名・容量を確かめてから保存ジョブを投入し、取り込み画面へ戻る（PRC-05・06）。</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var chosen = Chosen.ToList();
        if (chosen.Count == 0 || chosen.Any(s => s.HasGspError))
        {
            return;
        }

        if (_host.NeedsSaveRoot || _host.Matches is null)
        {
            _shell.RequestSetup();
            return;
        }

        string? folderOverride = null;
        if (_host.Settings.AskSaveFolderEveryTime)
        {
            folderOverride = PickFolder(SavePathRule.FolderFor(_host.Settings.SaveRoot!, SaveKind.Cut, Analysis.Recording.RecordedAt));
            if (folderOverride is null)
            {
                return;
            }
        }

        var pattern = _host.Settings.FileNamePattern;
        var numbered = SavePlanner.WithSaveNumbers(Analysis, chosen.Select(c => c.Segment));
        var plan = SavePlanner.Create(Analysis, [.. numbered.Zip(chosen, (segment, vm) => (segment, vm.Info))],
            _host.Settings.SaveRoot!, pattern, folderOverride, File.Exists);

        if (plan.Conflicts.Count > 0)
        {
            var answer = await AskAsync(new Prompt(
                $"保存先に同じ名前のファイルが {plan.Conflicts.Count} 件あります",
                "選んだ方法を、同じ名前のファイルがある試合すべてに使います。",
                [
                    new PromptChoice(nameof(ConflictPolicy.Skip), "その試合を保存しない"),
                    new PromptChoice(nameof(ConflictPolicy.Overwrite), "上書きする"),
                    new PromptChoice(nameof(ConflictPolicy.Rename), "別の名前で保存する（末尾に番号）", IsPrimary: true),
                ]));
            if (!Enum.TryParse<ConflictPolicy>(answer, out var policy))
            {
                return;
            }

            plan = SavePlanner.ApplyPolicy(plan, policy, Analysis, pattern, File.Exists);
            if (plan.Items.Count == 0)
            {
                return;
            }
        }

        if (plan.RequiredBytes > 0 && FreeSpace(plan.Folder) is long free && plan.RequiredBytes > free)
        {
            var answer = await AskAsync(new Prompt(
                "空き容量が足りない可能性があります",
                $"必要な容量の目安は {FileSizeFormat.Humanize(plan.RequiredBytes)}、保存先の空きは {FileSizeFormat.Humanize(free)} です。" +
                "足りなくなった時点で保存を止めます（保存し終えた試合は残ります）。",
                [new PromptChoice("continue", "このまま保存する", IsPrimary: true)]));
            if (answer is null)
            {
                return;
            }
        }

        try
        {
            var queued = _host.Jobs.Enqueue(JobKind.Save, "保存", $"{Analysis.Recording.Name}（{plan.Items.Count} 試合）",
                [Analysis.Recording.Path ?? Analysis.Recording.Name], CreateSave(Analysis, plan.Items));
            Item.AttachSave(queued, plan.Items, _host.Matches);
        }
        catch (JobConflictException)
        {
            _shell.ShowToast(new ShellToast("この録画は別の処理が進んでいます。終わってから保存してください。", null, null, IsError: true));
            return;
        }

        _shell.NavigateCommand.Execute(ShellPage.Import);
    }

    /// <summary>「検出の調整（再解析）」: 検出方法を選んで、この録画だけ解析し直す（確認中の修正は消える）。</summary>
    [RelayCommand]
    private async Task ReanalyzeAsync()
    {
        var current = _host.Settings.Profile;
        string Label(DetectionProfile profile) =>
            DetectionProfiles.Label(profile) + (profile == current ? "（今の設定）" : "");
        var answer = await AskAsync(new Prompt(
            "検出の調整（この録画だけ解析し直す）",
            "切れ目の見つけ方を選んで、この録画を解析し直します。確認中の修正は消えます。既定の方法を変えるときは「設定」で。",
            [
                new PromptChoice(nameof(DetectionProfile.SilenceOnly), Label(DetectionProfile.SilenceOnly)),
                new PromptChoice(nameof(DetectionProfile.BlackOnly), Label(DetectionProfile.BlackOnly)),
                new PromptChoice(nameof(DetectionProfile.Custom), Label(DetectionProfile.Custom)),
                new PromptChoice(nameof(DetectionProfile.Standard), Label(DetectionProfile.Standard), IsPrimary: true),
            ]));
        if (!Enum.TryParse<DetectionProfile>(answer, out var chosen))
        {
            return;
        }

        _shell.ImportPage.Reanalyze(Item, DetectionProfiles.Resolve(chosen, _host.Settings.CustomDetection));
        _shell.NavigateCommand.Execute(ShellPage.Import);
    }

    private static long? DefaultFreeSpace(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? DefaultPickFolder(string initial)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "この録画の試合の保存先を選ぶ" };
        if (Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
