using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// シェル（SCR-13）。左ナビでページを切り替え、ジョブパネル（SCR-20）・通知・終了確認を重ねて出すメインウィンドウ。
/// </summary>
public partial class ShellWindow : Window
{
    private readonly DispatcherTimer _toastTimer = new();
    private bool _closeConfirmed;

    public ShellWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        WindowPlacementService.Apply(this, "Shell");

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            viewModel.DismissToastCommand.Execute(null);
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Toast))
            {
                RestartToastTimer();
            }
        };

        // 終了確認で「中止して終了」「待ってから終了」が選ばれたら閉じる
        viewModel.CloseRequested += (_, _) =>
        {
            _closeConfirmed = true;
            Close();
        };
        Closing += (_, e) =>
        {
            if (!_closeConfirmed && !viewModel.TryExit())
            {
                e.Cancel = true;
                return;
            }

            WindowPlacementService.Save(this, "Shell");
        };
        Closed += (_, _) => viewModel.OnClosed();
        Loaded += (_, _) => SafeAsync.Run(viewModel.InitializeAsync, "ShellWindow.Loaded");
    }

    private ShellViewModel ViewModel => (ShellViewModel)DataContext;

    // 通知は成功 4 秒・失敗 8 秒で消す（ホバー中は止める）
    private void RestartToastTimer()
    {
        _toastTimer.Stop();
        if (ViewModel.Toast is { } toast)
        {
            _toastTimer.Interval = TimeSpan.FromSeconds(toast.IsError ? 8 : 4);
            _toastTimer.Start();
        }
    }

    private void Toast_MouseEnter(object sender, MouseEventArgs e) => _toastTimer.Stop();

    private void Toast_MouseLeave(object sender, MouseEventArgs e) => RestartToastTimer();

    private void OpenHelp_Click(object sender, RoutedEventArgs e)
        => new HelpWindow { Owner = this }.ShowDialog();

    // 隠したページで開いている絞り込みなどの一覧（ポップアップ）を閉じる（PRC-22 (1)。画面は捨てずに持ち続けるため）
    private void PageHost_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && sender is DependencyObject host)
        {
            ClosePopups(host);
        }
    }

    private static void ClosePopups(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Popup { IsOpen: true } popup)
            {
                popup.SetCurrentValue(Popup.IsOpenProperty, false); // 開いた丸ボタン（IsChecked）にも戻る
            }

            ClosePopups(child);
        }
    }

    // どのページへのドロップでも録画を取り込む（取り込み画面のドロップ域を強調する）
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        var files = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        ViewModel.IsDraggingFiles = files;
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => ViewModel.IsDraggingFiles = false;

    private void Window_Drop(object sender, DragEventArgs e)
    {
        ViewModel.IsDraggingFiles = false;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            SafeAsync.Run(() => ViewModel.AcceptDroppedFilesAsync(files), "ShellWindow.Drop");
        }
    }
}
