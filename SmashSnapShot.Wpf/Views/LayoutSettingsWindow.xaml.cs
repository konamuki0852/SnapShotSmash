using System.Windows;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// レイアウト（行の高さ）など普段触らないパラメータを編集する設定ウィンドウ。
/// ショート編集の ViewModel を共有し、変更はプレビューに即反映される。
/// </summary>
public partial class LayoutSettingsWindow : Window
{
    public LayoutSettingsWindow(object dataContext)
    {
        InitializeComponent();
        DataContext = dataContext;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
