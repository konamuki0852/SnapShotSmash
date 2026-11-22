using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace SmashSnapShot.Wpf.Views;

/// <summary>カード・タイル（ボタン）の中にボタン（お気に入りの星）を置いたときの入力の見分け。</summary>
internal static class CardInput
{
    /// <summary>入力の元が、カード <paramref name="card"/> の中にある別のボタンか。</summary>
    public static bool IsFromInnerButton(DependencyObject? source, object card)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, card); node = Parent(node))
        {
            if (node is ButtonBase)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
}
