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

        // 自動分割モード（PRC-23）: 窓・ダイアログを出さずに 1 回分割して終える。設定は読むだけ。
        if (ScheduledSplitMode.IsRequested(e.Args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += (_, args) =>
            {
                AppLog.Error("Schedule UnhandledException", args.Exception);
                args.Handled = true;
                Shutdown(1);
            };
            Task.Run(ScheduledSplitMode.Run).ContinueWith(
                t => Dispatcher.BeginInvoke(() => Shutdown(t.IsCompletedSuccessfully ? t.Result : 1)),
                TaskScheduler.Default);
            return;
        }

        // Material コントロールをダーク配色にする（本アプリのダークテーマに合わせる）。
        // Primary トークンは App.xaml で赤アクセントに上書き済み（直接エントリが優先）。
        MaterialThemeManager.Apply(MaterialTheme.Dark);

        // 過去セッションの一時ファイル残骸を回収（自動分割が動いている間はその作業フォルダを消さないよう回収しない）
        if (!ScheduledSplitMode.IsRunning())
        {
            Task.Run(TempCleanup.CleanupOld);
        }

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

        // 自動分割の予約を登録し直す（アプリを移動・更新しても実行ファイルの場所が合うように。PRC-24）
        if (settings.Schedule?.Enabled == true)
        {
            var time = settings.Schedule.TimeOfDay;
            Task.Run(async () =>
            {
                try { await new ScheduledTaskService().RegisterAsync(time).ConfigureAwait(false); }
                catch (ScheduledTaskException ex) { AppLog.Error("Schedule.Reregister", ex); }
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
