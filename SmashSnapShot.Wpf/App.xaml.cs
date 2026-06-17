using System.Windows;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 過去セッションの一時ファイル残骸を回収
        Task.Run(TempCleanup.CleanupOld);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("UnhandledException", args.Exception);
            MessageBox.Show($"予期しないエラーが発生しました:\n{args.Exception.Message}",
                AppPaths.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}
