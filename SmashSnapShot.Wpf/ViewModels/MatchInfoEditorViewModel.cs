using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// 保存済みの試合の試合情報を直す欄（SCR-16 操作 5）。直した項目の出所は手修正にする（直していない項目は元の出所のまま）。
/// </summary>
public sealed partial class MatchInfoEditorViewModel(MatchInfo original) : ObservableObject
{
    [ObservableProperty]
    private MatchOutcome? outcome = original.Outcome;

    [ObservableProperty]
    private string? opponentFighter = original.OpponentFighter;

    [ObservableProperty]
    private string? myFighter = original.MyFighter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GspError), nameof(HasGspError))]
    private string gspText = original.Gsp is long gsp ? GspParsing.Format(gsp) : "";

    public string? GspError => ReviewSegmentViewModel.TryParseGsp(GspText, out _) ? null : "世界戦闘力は 7〜8 桁の数字で入力してください";

    public bool HasGspError => GspError is not null;

    /// <summary>確定させる試合情報。</summary>
    public MatchInfo Info
    {
        get
        {
            ReviewSegmentViewModel.TryParseGsp(GspText, out var gsp);
            var fighterChanged = Blank(OpponentFighter) != original.OpponentFighter || Blank(MyFighter) != original.MyFighter;
            return new MatchInfo(
                Outcome: Outcome,
                OutcomeSource: Outcome != original.Outcome ? InfoSource.Manual : original.OutcomeSource,
                Gsp: gsp,
                GspSource: gsp != original.Gsp ? (gsp is null ? null : InfoSource.Manual) : original.GspSource,
                MyFighter: Blank(MyFighter),
                OpponentFighter: Blank(OpponentFighter),
                FighterSource: fighterChanged ? InfoSource.Manual : original.FighterSource,
                TotalGsp: original.TotalGsp);
        }
    }

    /// <summary>何か直したか。</summary>
    public bool IsChanged => Info != original;

    [RelayCommand]
    private void SetOutcome(MatchOutcome value) => Outcome = value;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
