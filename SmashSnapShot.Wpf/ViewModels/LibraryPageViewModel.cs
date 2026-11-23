using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>試合ライブラリの表示（試合一覧／戦績）。</summary>
public enum LibraryView
{
    Matches,
    Stats,
}

/// <summary>期間の選択肢（Period が null は「期間を指定」）。</summary>
public sealed record PeriodOption(string Label, StatsPeriod? Period)
{
    /// <summary>支援技術に読ませる名前（一覧の項目名になる）。</summary>
    public override string ToString() => Label;
}

/// <summary>相手キャラの絞り込みの選択肢（試合のあるキャラだけ・件数つき）。</summary>
public sealed partial class OpponentOption(string name, int count) : ObservableObject
{
    public string Name { get; } = name;

    public int Count { get; } = count;

    public string Label => $"{Name}（{Count}）";

    [ObservableProperty]
    private bool isChecked;

    /// <summary>支援技術に読ませる名前（一覧の項目名になる）。</summary>
    public override string ToString() => Label;
}

/// <summary>この試合のショート（詳細パネル）。</summary>
public sealed record MatchShortItem(long Id, string FileName, bool Uploaded)
{
    public string StateLabel => Uploaded ? "投稿済み" : "未投稿";
}

/// <summary>
/// 試合ライブラリ（SCR-16）の ViewModel。期間・勝敗・相手キャラ・ショート・検索・並べ替えで試合を絞り（PRC-17）、
/// 統計タイルと戦績（PRC-18）を出し、選んだ試合の詳細・修正・判定し直し・外す・ショート作成への入口を持つ。
/// </summary>
public sealed partial class LibraryPageViewModel : ObservableObject
{
    /// <summary>カード 1 枚の目安の幅（一覧の幅から列数を決める）。</summary>
    public const double CardWidth = 220;

    /// <summary>列数の範囲。</summary>
    public const int MinColumns = 2;

    public const int MaxColumns = 6;

    /// <summary>v1.x 取り込みの案内を出し終えたことを記録する管理情報のキー。</summary>
    public const string ImportNoticeShownKey = "v1_import_notice_shown_at";

    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private readonly Dictionary<long, LibraryMatchViewModel> _cards = [];
    private List<LibraryMatchViewModel> _list = [];
    private IReadOnlyList<ShortRecord> _shorts = [];
    private LibraryMatchViewModel? _anchor;
    private bool _suspendRefresh;
    private CancellationTokenSource? _searchDelay;

    public LibraryPageViewModel(AppHost host, ShellViewModel shell)
    {
        _host = host;
        _shell = shell;
        Loader = new StagedLoader(host.UiContext);
        PeriodOptions =
        [
            new("今日", StatsPeriod.Today),
            new("今週", StatsPeriod.ThisWeek),
            new("今月", StatsPeriod.ThisMonth),
            new("過去 30 日", StatsPeriod.Last30Days),
            new("すべて", StatsPeriod.All),
            new("期間を指定", null),
        ];
        selectedPeriod = PeriodOptions[1];
        CreateRejudge = targets =>
        {
            var job = new RejudgeMatchesJob(targets, JudgeItems.All, new MatchInfoUpdater(_host.Matches!), _host.Settings.DefaultMyFighter);
            return (job.Keys, job.RunAsync);
        };
        RecycleFile = path => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        LoadImportNotice();

        // 試合の中身が変わるジョブ（判定し直す・保存・取り込み/再構築・ショートの書き出し）が終わったら読み直す
        host.Jobs.JobFinished += (_, job) =>
        {
            if (job.Kind is JobKind.Rejudge or JobKind.Save or JobKind.Import or JobKind.Render)
            {
                Refresh();
            }
        };

        // 試合ファイルの有無が後から分かった（PRC-22 (2)）: そのカードの印とボタンの可否を直す
        host.Files.Changed += (_, path) => OnFileStateChanged(path);
    }

    /// <summary>再判定ジョブの対象キーと本体を作る（テストでは差し替える）。</summary>
    internal Func<IReadOnlyList<MatchRecord>, (IReadOnlyCollection<string> Keys, Func<JobContext, Task<object?>> Body)> CreateRejudge { get; set; }

    /// <summary>ファイルをごみ箱へ移す（テストでは差し替える）。</summary>
    internal Action<string> RecycleFile { get; set; }

    /// <summary>検索の入力から一覧を絞るまでの待ち（打鍵ごとに読み直さない）。</summary>
    internal TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    public bool HasDb => _host.Matches is not null;

    // ---- 表示と絞り込み（SCR-16-I01・I06〜I11） ----

    [ObservableProperty]
    private LibraryView view = LibraryView.Matches;

    public IReadOnlyList<PeriodOption> PeriodOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomPeriod))]
    private PeriodOption selectedPeriod;

    public bool IsCustomPeriod => SelectedPeriod.Period is null;

    [ObservableProperty]
    private DateTime? customFrom;

    [ObservableProperty]
    private DateTime? customTo;

    [ObservableProperty]
    private OutcomeFilter outcome;

    [ObservableProperty]
    private ShortFilter shortFilter;

    /// <summary>お気に入りの試合だけにする（SCR-16-I22）。</summary>
    [ObservableProperty]
    private bool favoritesOnly;

    [ObservableProperty]
    private MatchSort sort;

    [ObservableProperty]
    private string search = "";

    /// <summary>特定の録画の試合だけ（取り込み画面の「ライブラリで見る」）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecordingFilter))]
    private long? recordingFilter;

    [ObservableProperty]
    private string? recordingFilterText;

    public bool HasRecordingFilter => RecordingFilter is not null;

    /// <summary>相手キャラの選択肢（期間内に試合のあるキャラ）。</summary>
    public ObservableCollection<OpponentOption> OpponentOptions { get; } = [];

    /// <summary>相手キャラの絞り込みの表示（「相手キャラ」「マリオ ほか 1」）。</summary>
    public string OpponentFilterText
    {
        get
        {
            var chosen = OpponentOptions.Where(o => o.IsChecked).Select(o => o.Name).ToList();
            return chosen.Count switch
            {
                0 => "相手キャラ",
                1 => chosen[0],
                _ => $"{chosen[0]} ほか {chosen.Count - 1}",
            };
        }
    }

    /// <summary>絞り込みの丸ボタンの表示（現在の選択）。</summary>
    public string PeriodText => SelectedPeriod.Label;

    public string ShortFilterText => ShortFilter switch
    {
        ShortFilter.Made => "ショート作成済み",
        ShortFilter.NotMade => "ショート未作成",
        _ => "ショート",
    };

    public string SortText => Sort switch
    {
        MatchSort.OldestFirst => "古い順",
        MatchSort.GspHighFirst => "世界戦闘力の高い順",
        MatchSort.GspLowFirst => "世界戦闘力の低い順",
        _ => "新しい順",
    };

    [RelayCommand]
    private void SelectPeriod(PeriodOption option) => SelectedPeriod = option;

    [RelayCommand]
    private void SetShortFilter(ShortFilter value) => ShortFilter = value;

    [RelayCommand]
    private void SetSort(MatchSort value) => Sort = value;

    public bool HasFilters => Outcome != OutcomeFilter.All || ShortFilter != ShortFilter.All || FavoritesOnly || OpponentOptions.Any(o => o.IsChecked)
        || !string.IsNullOrWhiteSpace(Search) || HasRecordingFilter;

    partial void OnFavoritesOnlyChanged(bool value) => Refresh();

    /// <summary>
    /// カードの星（SCR-16-I21）: お気に入りを付け外しする。一覧は読み直さず、押したカードの星だけを替える
    /// （お気に入りで絞っているときに外しても、読み直すまではその場に残る＝押し間違えてもすぐ戻せる）。
    /// </summary>
    [RelayCommand]
    private void ToggleFavorite(LibraryMatchViewModel? card)
    {
        if (card is null || _host.Matches is null)
        {
            return;
        }

        try
        {
            _host.Matches.SetFavorite(card.Record.Id, !card.IsFavorite);
            card.IsFavorite = !card.IsFavorite;
        }
        catch (DbException ex)
        {
            AppLog.Error("Library.Favorite", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
        }
    }

    partial void OnSelectedPeriodChanged(PeriodOption value) => Refresh();

    partial void OnCustomFromChanged(DateTime? value) => Refresh();

    partial void OnCustomToChanged(DateTime? value) => Refresh();

    partial void OnOutcomeChanged(OutcomeFilter value) => Refresh();

    partial void OnShortFilterChanged(ShortFilter value) => Refresh();

    partial void OnSortChanged(MatchSort value) => Refresh();

    partial void OnRecordingFilterChanged(long? value) => Refresh();

    partial void OnViewChanged(LibraryView value) => Refresh();

    partial void OnSearchChanged(string value)
    {
        _searchDelay?.Cancel();
        if (SearchDelay <= TimeSpan.Zero)
        {
            Refresh();
            return;
        }

        var cts = _searchDelay = new CancellationTokenSource();
        SafeAsync.Run(async () =>
        {
            try
            {
                await Task.Delay(SearchDelay, cts.Token);
                Refresh();
            }
            catch (TaskCanceledException)
            {
                // 次の入力が来た
            }
        }, "Library.Search");
    }

    [RelayCommand]
    private void ClearFilters()
    {
        ClearFiltersCore();
        Refresh();
    }

    private void ClearFiltersCore()
    {
        _suspendRefresh = true;
        Outcome = OutcomeFilter.All;
        ShortFilter = ShortFilter.All;
        FavoritesOnly = false;
        Search = "";
        RecordingFilter = null;
        foreach (var option in OpponentOptions)
        {
            option.IsChecked = false;
        }

        _suspendRefresh = false;
    }

    [RelayCommand]
    private void ClearRecordingFilter() => RecordingFilter = null;

    /// <summary>相手キャラのチェックを変えた（画面のチェック欄から）。</summary>
    [RelayCommand]
    private void OpponentsChanged() => Refresh();

    /// <summary>取り込み画面の「ライブラリで見る」: その録画の試合だけを、期間を問わず出す。</summary>
    public void ShowRecording(long? recordingId)
    {
        _suspendRefresh = true;
        View = LibraryView.Matches;
        if (recordingId is not null)
        {
            SelectedPeriod = PeriodOptions.First(p => p.Period == StatsPeriod.All);
        }

        RecordingFilter = recordingId;
        _suspendRefresh = false;
        Refresh();
    }

    /// <summary>試合を 1 件選んだ状態にする（その録画の試合を出して選ぶ）。試合が無ければ何もしない。</summary>
    public void ShowMatch(long matchId)
    {
        MatchRecord? match;
        try
        {
            match = _host.Matches?.Get(matchId);
        }
        catch (DbException ex)
        {
            AppLog.Error("Library.ShowMatch", ex);
            return;
        }

        if (match is null)
        {
            return;
        }

        // 一覧は段階的に入るので、選ぶ試合を覚えておき、一覧を入れたときに選ぶ（PRC-22 (4)）
        _pendingSelectId = matchId;
        ClearFiltersCore();
        ShowRecording(match.RecordingId);
    }

    /// <summary>統計タイル「ショート候補」: 勝ち・ショート未作成に絞る。</summary>
    [RelayCommand]
    private void ShowShortCandidates()
    {
        _suspendRefresh = true;
        View = LibraryView.Matches;
        Outcome = OutcomeFilter.Win;
        ShortFilter = ShortFilter.NotMade;
        _suspendRefresh = false;
        Refresh();
    }

    /// <summary>戦績の相手キャラの行: そのキャラに絞った試合一覧へ。</summary>
    [RelayCommand]
    private void FilterByOpponent(string name)
    {
        if (name == StatsQuery.UnknownFighterLabel)
        {
            return; // キャラの分からない試合は相手キャラでは絞れない
        }

        _suspendRefresh = true;
        foreach (var option in OpponentOptions)
        {
            option.IsChecked = option.Name == name;
        }

        View = LibraryView.Matches;
        _suspendRefresh = false;
        Refresh();
    }

    // ---- 統計タイル（SCR-16-I02〜I05） ----

    [ObservableProperty]
    private StatsSummary summary = new(0, 0, 0, 0, 0, 0, 0);

    [ObservableProperty]
    private GspTrend trend = new([], null, null);

    public string MatchesTileTitle => $"{LibraryDisplay.PeriodLabel(SelectedPeriod.Period)}の試合";

    public string SessionsText => $"セッション {Summary.Sessions} 回";

    public string WinRateText => LibraryDisplay.WinRate(Summary.WinRate);

    public double WinRateValue => Summary.WinRate ?? 0;

    public string RecordText => Summary.Unknown + Summary.Unjudged > 0
        ? $"{Summary.Wins} 勝 {Summary.Losses} 敗 ・ 判定不可 {Summary.Unknown + Summary.Unjudged}"
        : $"{Summary.Wins} 勝 {Summary.Losses} 敗";

    /// <summary>世界戦闘力のタイルの見出し（世界戦闘力はキャラごとの値なので、どのキャラの値かを添える）。</summary>
    public string GspTileTitle => SelectedGspFighter is { } fighter ? $"世界戦闘力（{fighter}）" : "世界戦闘力";

    public string GspLatestText => Trend.Latest is long gsp ? GspParsing.Format(gsp) : "—";

    public string GspChangeText => Trend.Change is null ? "" : $"{LibraryDisplay.GspChange(Trend.Change)}（{LibraryDisplay.PeriodLabel(SelectedPeriod.Period)}）";

    public bool IsGspDown => Trend.Change < 0;

    /// <summary>世界戦闘力の推移の値（小グラフ・戦績のグラフ）。</summary>
    public IReadOnlyList<double> TrendValues => [.. Trend.Points.Select(p => (double)p.Gsp)];

    /// <summary>戦績の世界戦闘力の推移グラフの軸（点が 2 つ未満なら null）。</summary>
    public GspAxis? TrendAxis => GspAxis.For(Trend.Points);

    public string ShortCandidatesText => $"{Summary.ShortCandidates} 件";

    partial void OnSummaryChanged(StatsSummary value)
    {
        foreach (var name in new[] { nameof(SessionsText), nameof(WinRateText), nameof(WinRateValue), nameof(RecordText), nameof(ShortCandidatesText), nameof(MatchesTileTitle) })
        {
            OnPropertyChanged(name);
        }
    }

    partial void OnTrendChanged(GspTrend value)
    {
        foreach (var name in new[] { nameof(GspLatestText), nameof(GspChangeText), nameof(IsGspDown), nameof(TrendValues), nameof(GspTrendEmptyText), nameof(TrendAxis) })
        {
            OnPropertyChanged(name);
        }
    }

    // ---- 世界戦闘力の推移を見るキャラ（SCR-16-I20）と総合世界戦闘力（I15） ----

    /// <summary>推移を見られる自分キャラ（これまでに使った自分キャラすべて。直近に使った順。期間によらない）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGspFighterOptions))]
    private IReadOnlyList<string> gspFighterOptions = [];

    /// <summary>世界戦闘力の推移を見るキャラ（統計タイルと戦績の推移に効く）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GspTileTitle))]
    private string? selectedGspFighter;

    public bool HasGspFighterOptions => GspFighterOptions.Count > 0;

    /// <summary>統計タイルの見出し（I04）から推移を見るキャラを選ぶ。</summary>
    [RelayCommand]
    private void SelectGspFighter(string? fighter) => SelectedGspFighter = fighter;

    /// <summary>世界戦闘力の推移が空のときの案内（期間内に選んだキャラの記録が無いときはそう言う）。</summary>
    public string GspTrendEmptyText => SelectedGspFighter is { } fighter
        ? $"{LibraryDisplay.PeriodLabel(SelectedPeriod.Period)}に{fighter}の世界戦闘力の分かる試合がありません"
        : "世界戦闘力の分かる試合がありません";

    [ObservableProperty]
    private GspTrend totalTrend = new([], null, null);

    public string TotalGspLatestText => TotalTrend.Latest is long total ? GspParsing.Format(total) : "—";

    public string TotalGspChangeText => TotalTrend.Change is null ? "" : $"{LibraryDisplay.GspChange(TotalTrend.Change)}（{LibraryDisplay.PeriodLabel(SelectedPeriod.Period)}）";

    /// <summary>総合世界戦闘力の推移の値（戦績のグラフ）。</summary>
    public IReadOnlyList<double> TotalTrendValues => [.. TotalTrend.Points.Select(p => (double)p.Gsp)];

    /// <summary>総合世界戦闘力の推移グラフの軸（点が 2 つ未満なら null）。</summary>
    public GspAxis? TotalTrendAxis => GspAxis.For(TotalTrend.Points);

    partial void OnTotalTrendChanged(GspTrend value)
    {
        foreach (var name in new[] { nameof(TotalGspLatestText), nameof(TotalGspChangeText), nameof(TotalTrendValues), nameof(TotalTrendAxis) })
        {
            OnPropertyChanged(name);
        }
    }

    partial void OnSelectedGspFighterChanged(string? value)
    {
        if (_suspendRefresh || _host.Stats is null)
        {
            return;
        }

        try
        {
            Trend = _host.Stats.Trend(CurrentRange(), value);
        }
        catch (Exception ex)
        {
            AppLog.Error("Library.Trend", ex);
        }
    }

    /// <summary>推移を見るキャラの候補と、選ぶキャラを入れる（選び方は <see cref="Load"/>。推移を読み直さない）。</summary>
    private void ApplyGspFighters(IReadOnlyList<string> fighters, string? keep)
    {
        var suspended = _suspendRefresh;
        _suspendRefresh = true;
        try
        {
            GspFighterOptions = fighters;
            SelectedGspFighter = keep;
        }
        finally
        {
            _suspendRefresh = suspended;
        }
    }

    // ---- 戦績（SCR-16-I15〜I17） ----

    [ObservableProperty]
    private IReadOnlyList<FighterStat> opponentStats = [];

    [ObservableProperty]
    private IReadOnlyList<FighterStat> myFighterStats = [];

    [ObservableProperty]
    private IReadOnlyList<DailyStat> dailyStats = [];

    // ---- 一覧（SCR-16-I12・I13・I19） ----

    /// <summary>カード格子の列数（一覧の幅から決める。既定 4）。</summary>
    [ObservableProperty]
    private int columns = 4;

    /// <summary>一覧の幅が変わった: 列数を変え、行を組み直す（DB は読み直さない）。</summary>
    public void SetColumns(int value)
    {
        value = Math.Clamp(value, MinColumns, MaxColumns);
        if (value == Columns)
        {
            return;
        }

        Columns = value;
        RebuildRows();
    }

    private void RebuildRows()
    {
        Rows.Clear();
        foreach (var row in LibraryDisplay.BuildRows(_list, Sort is MatchSort.NewestFirst or MatchSort.OldestFirst, Columns))
        {
            Rows.Add(row);
        }
    }

    /// <summary>一覧の行（録画の見出しとカードの並び）。</summary>
    public ObservableCollection<LibraryRow> Rows { get; } = [];

    /// <summary>一覧に出ている試合（並び順）。</summary>
    public IReadOnlyList<LibraryMatchViewModel> Matches => _list;

    /// <summary>試合が 1 件も無い（取り込みへ誘導する）。</summary>
    [ObservableProperty]
    private bool isLibraryEmpty;

    /// <summary>絞り込みの結果が 0 件。</summary>
    [ObservableProperty]
    private bool isFilteredEmpty;

    /// <summary>0 件のときの案内（絞り込みがあれば「条件に合う…」、期間だけなら「{期間}の試合はありません」）。</summary>
    public string EmptyMessage => HasFilters ? "条件に合う試合がありません" : $"{LibraryDisplay.PeriodLabel(SelectedPeriod.Period)}の試合はありません";

    public string EmptyActionText => HasFilters ? "絞り込みを解除" : "すべての期間を表示";

    /// <summary>0 件の案内のボタン: 絞り込みを解除する、または期間を「すべて」にする。</summary>
    [RelayCommand]
    private void ResolveEmpty()
    {
        if (HasFilters)
        {
            ClearFilters();
        }
        else
        {
            SelectedPeriod = PeriodOptions.First(p => p.Period == StatsPeriod.All);
        }
    }

    /// <summary>一覧の件数（「128 試合」）。</summary>
    public string CountText => $"{_list.Count:N0} 試合";

    // ---- 選択と詳細（SCR-16-I14・I18） ----

    public IReadOnlyList<LibraryMatchViewModel> SelectedMatches => [.. _list.Where(m => m.IsSelected)];

    public int SelectedCount => SelectedMatches.Count;

    /// <summary>1 件だけ選んでいるときのその試合。</summary>
    public LibraryMatchViewModel? SelectedMatch => SelectedCount == 1 ? SelectedMatches[0] : null;

    public bool IsSingleSelection => SelectedCount == 1;

    public bool IsMultiSelection => SelectedCount > 1;

    public string MultiSelectionText => $"{SelectedCount} 試合を選択中";

    public string RejudgeText => SelectedCount > 1 ? $"判定し直す（{SelectedCount} 試合）" : "判定し直す";

    public string RemoveText => SelectedCount > 1 ? $"ライブラリから外す（{SelectedCount} 試合）…" : "この試合をライブラリから外す…";

    /// <summary>この試合のショート。</summary>
    public IReadOnlyList<MatchShortItem> SelectedShorts => SelectedMatch is { } m
        ? [.. _shorts.Where(s => s.MatchId == m.Record.Id).Select(s => new MatchShortItem(s.Id, Path.GetFileName(s.Path), s.Uploaded))]
        : [];

    public string DetailTitle => SelectedMatch is { } m ? (m.Record.Info.OpponentFighter is { } o ? $"{o}戦" : "相手不明の試合") : "";

    public string DetailPlayedAt => SelectedMatch?.Record.PlayedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public string DetailMyFighter => SelectedMatch?.Record.Info.MyFighter ?? "—";

    /// <summary>元の録画（「17-17-41.mp4（2:28:05〜）」）。</summary>
    public string DetailRecording => SelectedMatch is { } m
        ? $"{(m.Record.RecordingPath is { } p ? Path.GetFileName(p) : m.Record.RecordingName)}" +
          (m.Record.StartSec is double s ? $"（{ImportDisplay.Duration(s)}〜）" : "")
        : "";

    public string DetailFileName => SelectedMatch is { } m ? Path.GetFileName(m.Record.ClipPath) : "";

    /// <summary>試合情報の修正欄（開いているときだけ）。</summary>
    [ObservableProperty]
    private MatchInfoEditorViewModel? editor;

    /// <summary>キャラ名の候補（正式名）。</summary>
    public IReadOnlyList<string> FighterChoices => _fighterChoices ??=
        [.. FighterNames.GetEffectiveEntries().Select(e => e.Value).Distinct().Order(StringComparer.CurrentCulture)];

    private IReadOnlyList<string>? _fighterChoices;

    /// <summary>カードを選ぶ。<paramref name="toggle"/>（Ctrl）は追加/解除、<paramref name="range"/>（Shift）は前に選んだカードからの範囲。</summary>
    public void Select(LibraryMatchViewModel card, bool toggle = false, bool range = false)
    {
        if (range && _anchor is not null && _list.Contains(_anchor))
        {
            var (a, b) = (_list.IndexOf(_anchor), _list.IndexOf(card));
            var (from, to) = a <= b ? (a, b) : (b, a);
            for (var i = 0; i < _list.Count; i++)
            {
                _list[i].IsSelected = (i >= from && i <= to) || (toggle && _list[i].IsSelected);
            }
        }
        else if (toggle)
        {
            card.IsSelected = !card.IsSelected;
            _anchor = card;
        }
        else
        {
            foreach (var other in _list)
            {
                other.IsSelected = other == card;
            }

            _anchor = card;
        }

        Editor = null;
        NotifySelection();
    }

    [RelayCommand]
    private void SelectCard(LibraryMatchViewModel card) => Select(card);

    private void NotifySelection()
    {
        foreach (var name in new[]
        {
            nameof(SelectedMatches), nameof(SelectedCount), nameof(SelectedMatch), nameof(IsSingleSelection), nameof(IsMultiSelection),
            nameof(MultiSelectionText), nameof(RejudgeText), nameof(RemoveText), nameof(SelectedShorts), nameof(DetailTitle),
            nameof(DetailPlayedAt), nameof(DetailMyFighter), nameof(DetailRecording), nameof(DetailFileName),
        })
        {
            OnPropertyChanged(name);
        }

        CreateShortCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
        RejudgeCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        BeginEditCommand.NotifyCanExecuteChanged();
    }

    // ---- 操作（SCR-16 操作 3〜8） ----

    private bool CanUseFile => SelectedMatch is { FileExists: true };

    /// <summary>この試合でショートを作る（主）。</summary>
    [RelayCommand(CanExecute = nameof(CanUseFile))]
    private void CreateShort() => _shell.OpenStudio(SelectedMatch!.Record);

    [RelayCommand(CanExecute = nameof(CanUseFile))]
    private void Play() => StartShell(SelectedMatch!.Record.ClipPath, null);

    [RelayCommand(CanExecute = nameof(CanUseFile))]
    private void OpenFolder() => StartShell("explorer.exe", $"/select,\"{SelectedMatch!.Record.ClipPath}\"");

    private bool CanEdit => SelectedMatch is not null;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void BeginEdit() => Editor = new MatchInfoEditorViewModel(SelectedMatch!.Record.Info);

    [RelayCommand]
    private void CancelEdit() => Editor = null;

    /// <summary>試合情報の修正を保存する（ファイル名の世界戦闘力・勝敗も合わせて変える。PRC-17）。</summary>
    [RelayCommand]
    private void SaveEdit()
    {
        if (Editor is not { HasGspError: false } editor || SelectedMatch is not { } card || _host.Matches is null)
        {
            return;
        }

        if (editor.IsChanged)
        {
            try
            {
                new MatchInfoUpdater(_host.Matches).Update(card.Record, editor.Info, DateTime.Now);
            }
            catch (Exception ex) when (ex is MatchFileRenameException or DbException)
            {
                var (summary, hint, _) = FriendlyError.Describe(ex);
                _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
                return;
            }
        }

        Editor = null;
        Refresh();
    }

    private bool CanRejudge => SelectedMatches.Any(m => m.FileExists);

    /// <summary>勝敗・世界戦闘力・キャラを判定し直す（選んだ試合。ファイルの無い試合は除く）。</summary>
    [RelayCommand(CanExecute = nameof(CanRejudge))]
    private void Rejudge()
    {
        var targets = SelectedMatches.Where(m => m.FileExists).Select(m => m.Record).ToList();
        if (targets.Count == 0 || _host.Matches is null)
        {
            return;
        }

        var (keys, body) = CreateRejudge(targets);
        try
        {
            _host.Jobs.Enqueue(JobKind.Rejudge, "判定し直す",
                targets.Count == 1 ? $"#{targets[0].MatchNo:000} {targets[0].Info.OpponentFighter ?? targets[0].RecordingName}" : $"{targets.Count} 試合",
                keys, body);
            _shell.ShowToast(new ShellToast($"判定し直しを始めました（{targets.Count} 試合）。終わると一覧に反映されます。", null, null, IsError: false));
        }
        catch (JobConflictException)
        {
            _shell.ShowToast(new ShellToast("選んだ試合の処理がまだ進んでいます。終わってからやり直してください。", null, null, IsError: true));
        }
    }

    private bool CanRemove => SelectedCount > 0;

    /// <summary>ライブラリから外す（確認。ファイルをごみ箱へ移すかを選べる。既定はファイルを残す）。</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveAsync()
    {
        var targets = SelectedMatches.Select(m => m.Record).ToList();
        if (targets.Count == 0 || _host.Matches is null)
        {
            return;
        }

        var prompt = new Prompt(
            $"{targets.Count} 試合をライブラリから外します",
            "試合データから外します。保存した試合ファイルはそのまま残ります（下のチェックでごみ箱へ移せます）。この試合から作ったショートは残ります。",
            [new PromptChoice("remove", "外す", IsPrimary: true)],
            optionLabel: "試合ファイルもごみ箱へ移す");
        Prompt = prompt;
        if (await prompt.Answer != "remove")
        {
            return;
        }

        try
        {
            _host.Matches.Remove([.. targets.Select(t => t.Id)]);
        }
        catch (DbException ex)
        {
            var (summary, hint, _) = FriendlyError.Describe(ex);
            _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
            return;
        }

        var failed = 0;
        if (prompt.IsOptionChecked)
        {
            foreach (var path in targets.Select(t => t.ClipPath).Where(File.Exists))
            {
                try
                {
                    RecycleFile(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    AppLog.Warn("Library.Recycle", $"{path}: {ex.Message}");
                    failed++;
                }
            }
        }

        _shell.ShowToast(new ShellToast(failed == 0
            ? $"{targets.Count} 試合をライブラリから外しました。"
            : $"{targets.Count} 試合をライブラリから外しました。{failed} 件のファイルはごみ箱へ移せませんでした。", null, null, IsError: failed > 0));
        _shell.RefreshCounts();
        Refresh();
    }

    /// <summary>この試合のショート: ショート一覧へ。</summary>
    [RelayCommand]
    private void OpenShort(MatchShortItem item) => _shell.NavigateCommand.Execute(ShellPage.Shorts);

    [RelayCommand]
    private void GoImport() => _shell.NavigateCommand.Execute(ShellPage.Import);

    // ---- 確認 ----

    [ObservableProperty]
    private Prompt? prompt;

    [RelayCommand]
    private void AnswerPrompt(string? key)
    {
        var current = Prompt;
        Prompt = null;
        current?.Choose(key);
    }

    // ---- v1.x 取り込みの案内（SCR-16 表示・活性条件） ----

    [ObservableProperty]
    private string? importNotice;

    [RelayCommand]
    private void DismissImportNotice()
    {
        ImportNotice = null;
        try
        {
            _host.Db?.SetMeta(ImportNoticeShownKey, DateTime.Now.ToString("s", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (DbException ex)
        {
            AppLog.Error("Library.ImportNotice", ex);
        }
    }

    /// <summary>v1.x の取り込みが終わった（通知の直後に案内を出す）。</summary>
    public void LoadImportNotice()
    {
        try
        {
            if (_host.Db is not { } db || db.GetMeta(ImportNoticeShownKey) is not null
                || db.GetMeta(V1Importer.SummaryKey) is not { } json
                || JsonSerializer.Deserialize<V1ImportSummary>(json) is not { } summary)
            {
                return;
            }

            ImportNotice = $"v1.x の試合 {summary.Matches} 件" + (summary.Shorts > 0 ? $"とショート {summary.Shorts} 件" : "") + "を取り込みました" +
                (summary.Missing > 0 ? $"（ファイルが見つからず取り込めなかったもの {summary.Missing} 件）。" : "。") +
                "勝敗が分からない試合は「判定し直す」で判定できます。";
        }
        catch (Exception ex) when (ex is DbException or JsonException)
        {
            AppLog.Error("Library.ImportNotice", ex);
        }
    }

    // ---- 読み直し ----

    /// <summary>このページが表示されたとき（ほかの画面での保存・修正を映す）。</summary>
    public void OnShown()
    {
        LoadImportNotice();
        Refresh();
    }

    // ---- 段階的表示（SCR-16・PRC-22 (4)） ----
    // 読み込む領域に「読み込み中」の印を立て、DB は UI スレッドの外でまとめて読み、統計タイル → 試合一覧（戦績の表示中は戦績の各タイル）の順に
    // 1 つずつ入れて描画を挟む。途中で新しい読み込みが始まったら古い結果は捨てる。

    /// <summary>段階的表示の手伝い（テストでは差し替える）。</summary>
    internal StagedLoader Loader { get; set; }

    private int _loadVersion;
    private long? _pendingSelectId;

    /// <summary>統計タイル（I02〜I05）を読み込み中。</summary>
    [ObservableProperty]
    private bool isSummaryLoading;

    /// <summary>試合一覧（I12）を読み込み中。</summary>
    [ObservableProperty]
    private bool isListLoading;

    /// <summary>戦績: 世界戦闘力の推移を読み込み中。</summary>
    [ObservableProperty]
    private bool isTrendLoading;

    /// <summary>戦績: 総合世界戦闘力の推移を読み込み中。</summary>
    [ObservableProperty]
    private bool isTotalTrendLoading;

    /// <summary>戦績: 日ごとの勝率を読み込み中。</summary>
    [ObservableProperty]
    private bool isDailyLoading;

    /// <summary>戦績: 相手キャラ別を読み込み中。</summary>
    [ObservableProperty]
    private bool isOpponentStatsLoading;

    /// <summary>戦績: 自分キャラ別を読み込み中。</summary>
    [ObservableProperty]
    private bool isMyFighterStatsLoading;

    /// <summary>絞り込みに従って、統計・一覧・戦績を読み直す（選択は残せる試合だけ残す）。読み込みは段階的に表示する。</summary>
    public void Refresh()
    {
        if (_suspendRefresh || _host.Matches is null || _host.Stats is null || _host.Shorts is null)
        {
            return;
        }

        SafeAsync.Run(RefreshAsync, "Library.Refresh");
    }

    private async Task RefreshAsync()
    {
        var version = ++_loadVersion;
        var stats = View == LibraryView.Stats;
        IsSummaryLoading = true;
        IsListLoading = !stats;
        IsTrendLoading = IsTotalTrendLoading = IsDailyLoading = IsOpponentStatsLoading = IsMyFighterStatsLoading = stats;
        try
        {
            await Loader.PaintAsync(); // 「読み込み中」を先に描かせる
            if (version != _loadVersion)
            {
                return;
            }

            var request = new LoadRequest(CurrentRange(), SelectedGspFighter, [.. OpponentOptions.Where(o => o.IsChecked).Select(o => o.Name)],
                Outcome, ShortFilter, FavoritesOnly, Search, RecordingFilter, Sort, stats);
            var data = await Loader.OffUiAsync(() => Load(request));
            if (version != _loadVersion)
            {
                return;
            }

            // 統計タイル
            Summary = data.Summary;
            ApplyGspFighters(data.Fighters, data.GspFighter);
            Trend = data.Trend;
            ApplyOpponentOptions(data.OpponentChoices, request.CheckedOpponents);
            IsSummaryLoading = false;
            if (!await PaintAndContinue(version))
            {
                return;
            }

            if (stats)
            {
                // 戦績の各タイル（上から）
                IsTrendLoading = false;
                if (!await PaintAndContinue(version))
                {
                    return;
                }

                TotalTrend = data.TotalTrend;
                IsTotalTrendLoading = false;
                if (!await PaintAndContinue(version))
                {
                    return;
                }

                DailyStats = data.Daily!;
                IsDailyLoading = false;
                if (!await PaintAndContinue(version))
                {
                    return;
                }

                OpponentStats = data.OpponentStats!;
                IsOpponentStatsLoading = false;
                if (!await PaintAndContinue(version))
                {
                    return;
                }

                MyFighterStats = data.MyFighterStats!;
                IsMyFighterStatsLoading = false;
                ApplyList(data);
            }
            else
            {
                TotalTrend = data.TotalTrend;
                ApplyList(data);
                IsListLoading = false;
            }
        }
        catch (DbException ex)
        {
            AppLog.Error("Library.Refresh", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsSummaryLoading = IsListLoading = false;
                IsTrendLoading = IsTotalTrendLoading = IsDailyLoading = IsOpponentStatsLoading = IsMyFighterStatsLoading = false;
            }
        }
    }

    // 描画を挟み、その間に新しい読み込みが始まっていなければ続ける
    private async Task<bool> PaintAndContinue(int version)
    {
        await Loader.PaintAsync();
        return version == _loadVersion;
    }

    /// <summary>読み込みに使う絞り込みの値（UI スレッドで写し取る）。</summary>
    private sealed record LoadRequest(PeriodRange Range, string? GspFighter, IReadOnlyList<string> CheckedOpponents, OutcomeFilter Outcome,
        ShortFilter Short, bool FavoritesOnly, string Search, long? RecordingId, MatchSort Sort, bool Stats);

    /// <summary>読み込んだもの（UI スレッドの外で作る）。</summary>
    private sealed record LoadResult(StatsSummary Summary, IReadOnlyList<string> Fighters, string? GspFighter, GspTrend Trend, GspTrend TotalTrend,
        IReadOnlyList<FighterStat> OpponentChoices, IReadOnlyList<FighterStat>? OpponentStats, IReadOnlyList<FighterStat>? MyFighterStats,
        IReadOnlyList<DailyStat>? Daily, IReadOnlyList<ShortRecord> Shorts, IReadOnlyList<MatchRecord> Records, int TotalCount);

    // DB からまとめて読む（UI スレッドの外。画面の状態には触れない）
    private LoadResult Load(LoadRequest request)
    {
        var stats = _host.Stats!;
        var range = request.Range;

        // 推移を見るキャラ: 選んだキャラは期間を変えても保つ。まだ選んでいない（または候補から消えた）ときは、
        // 期間内で直近に世界戦闘力の分かるキャラ（無ければ直近に使ったキャラ）
        var fighters = stats.MyFighters();
        var gspFighter = request.GspFighter is { } current && fighters.Contains(current)
            ? current
            : stats.GspFighters(range).FirstOrDefault() ?? fighters.FirstOrDefault();

        // 相手キャラの候補（期間内に試合のあるキャラ・件数つき）。チェックは候補に残るものだけ効かせる
        var byOpponent = stats.ByOpponent(range);
        var choices = byOpponent.Where(s => s.Name != StatsQuery.UnknownFighterLabel).ToList();
        var names = choices.Select(c => c.Name).ToHashSet();
        var records = _host.Matches!.List(new MatchQuery
        {
            From = range.From,
            To = range.To,
            Outcome = request.Outcome,
            Short = request.Short,
            FavoritesOnly = request.FavoritesOnly,
            Opponents = [.. request.CheckedOpponents.Where(names.Contains)],
            Search = request.Search,
            RecordingId = request.RecordingId,
            Sort = request.Sort,
        });

        return new LoadResult(
            stats.Summary(range), fighters, gspFighter, stats.Trend(range, gspFighter), stats.TotalTrend(range), choices,
            request.Stats ? byOpponent : null, request.Stats ? stats.ByMyFighter(range) : null, request.Stats ? stats.Daily(range) : null,
            _host.Shorts!.List(), records, _host.Matches.Count());
    }

    private void ApplyList(LoadResult data)
    {
        _shorts = data.Shorts;
        var uploaded = _shorts.Where(s => s.Uploaded && s.MatchId is not null).Select(s => s.MatchId!.Value).ToHashSet();
        var selected = _list.Where(m => m.IsSelected).Select(m => m.Record.Id).ToHashSet();
        _cards.Clear();
        _list = [.. data.Records.Select(r => _cards[r.Id] = new LibraryMatchViewModel(r, uploaded.Contains(r.Id), _host.Files) { IsSelected = selected.Contains(r.Id) })];
        if (_anchor is not null)
        {
            _anchor = _cards.GetValueOrDefault(_anchor.Record.Id);
        }

        RebuildRows();
        RecordingFilterText = RecordingFilter is not null && data.Records.Count > 0
            ? $"{LibraryDisplay.RecordingHeader(data.Records[0].RecordedAt)}の試合だけを表示しています"
            : RecordingFilter is not null ? "この録画の試合だけを表示しています" : null;
        IsLibraryEmpty = data.TotalCount == 0;
        IsFilteredEmpty = !IsLibraryEmpty && _list.Count == 0;

        Editor = null;
        OnPropertyChanged(nameof(Matches));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(EmptyActionText));
        OnPropertyChanged(nameof(OpponentFilterText));
        OnPropertyChanged(nameof(PeriodText));
        OnPropertyChanged(nameof(ShortFilterText));
        OnPropertyChanged(nameof(SortText));
        NotifySelection();

        // 選ぶ試合が決まっていれば（ShowMatch）、一覧を入れたここで選ぶ
        if (_pendingSelectId is long id)
        {
            _pendingSelectId = null;
            if (_cards.GetValueOrDefault(id) is { } card)
            {
                Select(card);
            }
        }
    }

    private void OnFileStateChanged(string path)
    {
        var affected = _list.Where(c => string.Equals(c.Record.ClipPath, path, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var card in affected)
        {
            card.NotifyFileState();
        }

        if (affected.Any(c => c.IsSelected))
        {
            CreateShortCommand.NotifyCanExecuteChanged();
            PlayCommand.NotifyCanExecuteChanged();
            OpenFolderCommand.NotifyCanExecuteChanged();
            RejudgeCommand.NotifyCanExecuteChanged();
        }
    }

    private PeriodRange CurrentRange()
    {
        if (RecordingFilter is not null)
        {
            return new PeriodRange(null, null);
        }

        if (SelectedPeriod.Period is StatsPeriod period)
        {
            return StatsMath.Range(period, DateTime.Now);
        }

        return new PeriodRange(CustomFrom?.Date, CustomTo?.Date.AddDays(1));
    }

    // 期間内に試合のある相手キャラを件数つきで並べる（読み込みを始めたときのチェックを残す）。
    private void ApplyOpponentOptions(IReadOnlyList<FighterStat> choices, IReadOnlyList<string> checkedOpponents)
    {
        var checkedNames = checkedOpponents.ToHashSet();
        OpponentOptions.Clear();
        foreach (var stat in choices)
        {
            OpponentOptions.Add(new OpponentOption(stat.Name, stat.Matches) { IsChecked = checkedNames.Contains(stat.Name) });
        }
    }

    private void StartShell(string file, string? arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments ?? "") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Warn("Library.Open", ex.Message);
            _shell.ShowToast(new ShellToast("開けませんでした。ファイルが移動・削除されていないか確認してください。", null, null, IsError: true));
        }
    }
}
