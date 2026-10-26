using System.Windows;
using System.Windows.Threading;
using MaterialControls;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf;

public partial class App : Application
{
    private AppHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Material コントロールをダーク配色にする（本アプリのダークテーマに合わせる）。
        // Primary トークンは App.xaml で赤アクセントに上書き済み（直接エントリが優先）。
        MaterialThemeManager.Apply(MaterialTheme.Dark);

        // 過去セッションの一時ファイル残骸を回収
        Task.Run(TempCleanup.CleanupOld);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("UnhandledException", args.Exception);
            MessageBox.Show($"予期しないエラーが発生しました:\n{args.Exception.Message}",
                AppPaths.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        // 起動処理（PRC-21）: 試合 DB とジョブキューを用意してシェルを開き、v1.x の登録情報があれば裏で取り込む
        var settings = AppSettings.Instance;
        var uiContext = SynchronizationContext.Current ?? new DispatcherSynchronizationContext(Dispatcher);
        _host = AppHost.Start(settings, settings.Save, LibraryDb.DefaultPath, uiContext);
        MainWindow = new ShellWindow(new ShellViewModel(_host));
        MainWindow.Show();
        _host.StartV1ImportIfNeeded();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
