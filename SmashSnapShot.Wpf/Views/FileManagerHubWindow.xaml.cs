using System.Windows;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Views;

/// <summary>ファイル管理のハブ（SCR-08）。カット動画／ショート化動画の一覧へ振り分ける。</summary>
public partial class FileManagerHubWindow : Window
{
    public FileManagerHubWindow()
    {
        InitializeComponent();
    }

    private void OpenCut_Click(object sender, RoutedEventArgs e)
        => new FileManagerWindow(ManagedFileKinds.Cut) { Owner = this }.Show();

    private void OpenShort_Click(object sender, RoutedEventArgs e)
        => new FileManagerWindow(ManagedFileKinds.Short) { Owner = this }.Show();
}
