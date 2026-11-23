using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// 読み込んでいる領域に重ねる覆い（SCR-16・SCR-18・PRC-22 (4)）。前の内容を薄くし、領域の中央に「読み込み中…」を出す。
/// 領域と同じ Grid のセルの最後に置き、<see cref="IsActive"/> を読み込み中の印に結ぶ。覆っているあいだは下の古い内容を押せない。
/// </summary>
public sealed class LoadingCover : Border
{
    /// <summary>読み込み中の表示文言。</summary>
    public const string Text = "読み込み中…";

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(LoadingCover),
        new PropertyMetadata(false, (d, e) => ((LoadingCover)d).Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

    public LoadingCover()
    {
        Visibility = Visibility.Collapsed;
        SetResourceReference(BackgroundProperty, "LoadingCoverBrush");
        var label = new TextBlock
        {
            Text = Text,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Child = label;
        AutomationProperties.SetName(this, "読み込み中");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }

    /// <summary>読み込み中（覆いを出す）。</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }
}
