using CommunityToolkit.Mvvm.ComponentModel;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>進捗ステップの状態（未着手 / 実行中 / 完了）。</summary>
public enum StepState { Pending, Active, Done }

/// <summary>進捗画面のステップ表示1行分（✔ 完了 / ▶ 実行中 / ・未着手）</summary>
public partial class StepViewModel : ObservableObject
{
    public StepViewModel(string stage, string label)
    {
        Stage = stage;
        Label = label;
    }

    public string Stage { get; }
    public string Label { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mark))]
    [NotifyPropertyChangedFor(nameof(Text))]
    [NotifyPropertyChangedFor(nameof(Heading))]
    private StepState state = StepState.Pending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    private string detail = "";

    /// <summary>このステップの進捗（0-100）。ステップごとの進捗バーに表示する。</summary>
    [ObservableProperty]
    private double progress;

    public string Mark => State switch
    {
        StepState.Done => "✔",
        StepState.Active => "▶",
        _ => "・"
    };

    /// <summary>マーク＋ステップ名（値は含めない。進捗バー左側のラベル用）。</summary>
    public string Heading => $"{Mark} {Label}";

    public string Text => string.IsNullOrEmpty(Detail) ? $"{Mark} {Label}" : $"{Mark} {Label} {Detail}";
}
