using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// 確認画面（SCR-15）の区間 1 つ。保存するか（チェック）と、確認中の試合情報（勝敗・キャラ・世界戦闘力）を持つ。
/// 直した項目は出所を手修正にする。
/// </summary>
public sealed partial class ReviewSegmentViewModel : ObservableObject
{
    /// <summary>手入力で受け付ける世界戦闘力の範囲（7〜8 桁）。</summary>
    public const long MinGsp = 1_000_000;

    public const long MaxGsp = 99_999_999;

    private readonly MatchInfo _original;

    public ReviewSegmentViewModel(AnalyzedSegment segment, bool selected)
    {
        Segment = segment;
        _original = segment.Info;
        isSelected = selected;
        outcome = segment.Info.Outcome;
        opponentFighter = segment.Info.OpponentFighter;
        myFighter = segment.Info.MyFighter;
        gspText = segment.Info.Gsp is long gsp ? GspParsing.Format(gsp) : "";
    }

    public AnalyzedSegment Segment { get; }

    public bool IsMatch => Segment.IsMatch;

    /// <summary>カードの番号（「#041」。試合以外は「試合以外」）。</summary>
    public string NumberText => Segment.MatchNo is int no ? $"#{no:000}" : "試合以外";

    /// <summary>長さ（「3:05」）。</summary>
    public string DurationText
    {
        get
        {
            var span = TimeSpan.FromSeconds(Math.Max(0, Math.Round(Segment.DurationSec)));
            return span.TotalHours >= 1
                ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
                : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");
        }
    }

    /// <summary>保存する（保存済みの区間は変えられない）。</summary>
    [ObservableProperty]
    private bool isSelected;

    /// <summary>この起動中に保存し終えた。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool isSaved;

    public bool CanEdit => !IsSaved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeLabel), nameof(IsOutcomeManual), nameof(Info))]
    private MatchOutcome? outcome;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpponentLabel), nameof(FightersLabel), nameof(IsFighterManual), nameof(Info))]
    private string? opponentFighter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FightersLabel), nameof(IsFighterManual), nameof(Info))]
    private string? myFighter;

    /// <summary>世界戦闘力の入力（3 桁区切り可。空は「読めなかった」）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GspError), nameof(HasGspError), nameof(GspLabel), nameof(IsGspManual), nameof(Info))]
    private string gspText;

    /// <summary>カードを試合情報の修正の表示にしている。</summary>
    [ObservableProperty]
    private bool isEditing;

    /// <summary>勝敗のピル（勝ち／負け／判定不可。試合以外・未判定は「—」）。</summary>
    public string OutcomeLabel => Outcome switch
    {
        MatchOutcome.Win => "勝ち",
        MatchOutcome.Lose => "負け",
        MatchOutcome.Unknown => "判定不可",
        _ => "—",
    };

    public string OpponentLabel => string.IsNullOrWhiteSpace(OpponentFighter) ? "—" : OpponentFighter!;

    /// <summary>カードの見出し「自分キャラ vs 相手キャラ」（分からない側は ？）。どちらのキャラかを取り違えないように並べて出す。</summary>
    public string FightersLabel => $"{FighterOrUnknown(MyFighter)} vs {FighterOrUnknown(OpponentFighter)}";

    private static string FighterOrUnknown(string? name) => string.IsNullOrWhiteSpace(name) ? "？" : name;

    public string GspLabel => ParsedGsp is long gsp ? GspParsing.Format(gsp) : "—";

    /// <summary>世界戦闘力の入力の誤り（正しければ null）。</summary>
    public string? GspError => TryParseGsp(GspText, out _) ? null : "世界戦闘力は 7〜8 桁の数字で入力してください";

    public bool HasGspError => GspError is not null;

    public bool IsOutcomeManual => Outcome != _original.Outcome;

    public bool IsFighterManual => OpponentFighter != _original.OpponentFighter || MyFighter != _original.MyFighter;

    public bool IsGspManual => ParsedGsp != _original.Gsp;

    /// <summary>確定させる試合情報（直した項目の出所は手修正）。</summary>
    public MatchInfo Info => new(
        Outcome: Outcome,
        OutcomeSource: IsOutcomeManual ? InfoSource.Manual : _original.OutcomeSource,
        Gsp: ParsedGsp,
        GspSource: IsGspManual ? (ParsedGsp is null ? null : InfoSource.Manual) : _original.GspSource,
        MyFighter: Blank(MyFighter),
        OpponentFighter: Blank(OpponentFighter),
        FighterSource: IsFighterManual ? InfoSource.Manual : _original.FighterSource,
        TotalGsp: _original.TotalGsp);

    private long? ParsedGsp => TryParseGsp(GspText, out var gsp) ? gsp : null;

    [RelayCommand]
    private void SetOutcome(MatchOutcome value) => Outcome = value;

    [RelayCommand]
    private void ToggleEditing() => IsEditing = !IsEditing;

    /// <summary>世界戦闘力の入力を読む。空は「無し」として正しい。3 桁区切り・空白は無視する。</summary>
    public static bool TryParseGsp(string? text, out long? gsp)
    {
        gsp = null;
        var digits = (text ?? "").Replace(",", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Trim();
        if (digits.Length == 0)
        {
            return true;
        }

        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < MinGsp or > MaxGsp)
        {
            return false;
        }

        gsp = value;
        return true;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
