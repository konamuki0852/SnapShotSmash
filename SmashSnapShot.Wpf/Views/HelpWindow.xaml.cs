using System.Windows;

namespace SmashSnapShot.Wpf.Views;

/// <summary>アプリの使い方を簡潔に示すヘルプウィンドウ。</summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
