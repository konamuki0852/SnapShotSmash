using System.Diagnostics;
using System.IO;
using System.Windows;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>ショート書き出しキューの状態を表示する非モーダルウィンドウ（単一インスタンス）。</summary>
public partial class ShortFormQueueWindow : Window
{
    private static ShortFormQueueWindow? _instance;

    private ShortFormQueueWindow()
    {
        InitializeComponent();
        DataContext = ShortFormRenderQueue.Instance;
        Closed += (_, _) => _instance = null;
    }

    /// <summary>キューウィンドウを表示（既に開いていれば前面化）。非モーダルで、エディタとは独立して残る。</summary>
    public static void ShowQueue()
    {
        if (_instance is null)
        {
            // エディタが閉じても残るよう、オーナーはホーム（メインウィンドウ）にする
            _instance = new ShortFormQueueWindow { Owner = Application.Current?.MainWindow };
            _instance.Show();
        }
        else
        {
            if (_instance.WindowState == WindowState.Minimized) _instance.WindowState = WindowState.Normal;
            _instance.Activate();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShortFormRenderJob job)
            job.Cts.Cancel();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShortFormRenderJob job
            && job.ResultPath is not null && File.Exists(job.ResultPath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{job.ResultPath}\"") { UseShellExecute = true });
        }
    }
}
