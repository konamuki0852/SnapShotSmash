using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace SmashSnapShot.Wpf.Services;

/// <summary>自動分割の予約（Windows タスク スケジューラ・IF-06）の登録・削除・即時起動。テストでは偽物に差し替える。</summary>
public interface IScheduledTaskService
{
    /// <summary>毎日 <paramref name="time"/> に自動分割モードで起動する予約を作る（あれば置き換える）。失敗は <see cref="ScheduledTaskException"/>。</summary>
    Task RegisterAsync(TimeOnly time);

    /// <summary>予約を消す（無ければ何もしない）。失敗は <see cref="ScheduledTaskException"/>。</summary>
    Task UnregisterAsync();

    /// <summary>予約を今すぐ動かす（「今すぐ分割する」）。失敗は <see cref="ScheduledTaskException"/>。</summary>
    Task RunNowAsync();
}

/// <summary>自動分割の予約を作れない・消せないことを表す（ERR-15）。</summary>
public sealed class ScheduledTaskException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// 自動分割の予約のタスク XML を作る（PRC-24・IF-06。純粋ロジック）。ログオン中の利用者の権限（InteractiveToken・
/// LeastPrivilege）で、毎日決まった時刻に実行ファイルを <c>--scheduled-split</c> で起動する。
/// </summary>
public static class ScheduledTaskXml
{
    /// <summary>タスク名（ルートフォルダ）。</summary>
    public const string TaskName = "SmashSnapShot-ScheduledSplit";

    /// <summary>自動分割モードの起動引数。</summary>
    public const string Argument = "--scheduled-split";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>タスク XML（宣言は UTF-16。ファイルも UTF-16 で書く）。</summary>
    /// <param name="executablePath">アプリの実行ファイルの絶対パス。</param>
    /// <param name="time">毎日起動する時刻。</param>
    /// <param name="today">開始日（今日）。</param>
    /// <param name="userId">ログオン中の利用者（<c>DOMAIN\user</c>）。</param>
    public static string Build(string executablePath, TimeOnly time, DateOnly today, string userId)
    {
        var start = today.ToDateTime(time).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "SmashSnapShot が録画を自動で分割します（設定の「スケジュール（自動分割）」）。")),
            new XElement(Ns + "Triggers",
                new XElement(Ns + "CalendarTrigger",
                    new XElement(Ns + "StartBoundary", start),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "ScheduleByDay", new XElement(Ns + "DaysInterval", "1")))),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userId),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "AllowHardTerminate", "true"),
                new XElement(Ns + "StartWhenAvailable", "true"),
                new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                new XElement(Ns + "IdleSettings",
                    new XElement(Ns + "StopOnIdleEnd", "false"),
                    new XElement(Ns + "RestartOnIdle", "false")),
                new XElement(Ns + "AllowStartOnDemand", "true"),
                new XElement(Ns + "Enabled", "true"),
                new XElement(Ns + "Hidden", "false"),
                new XElement(Ns + "RunOnlyIfIdle", "false"),
                new XElement(Ns + "WakeToRun", "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT23H"),
                new XElement(Ns + "Priority", "7")),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", executablePath),
                    new XElement(Ns + "Arguments", Argument),
                    new XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(executablePath) ?? ""))));
        return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>" + Environment.NewLine + task;
    }
}

/// <summary>
/// <c>schtasks.exe</c> で自動分割の予約を扱う（IF-06）。窓を出さず、30 秒で打ち切る。ネットワークは使わない。
/// </summary>
public sealed class ScheduledTaskService : IScheduledTaskService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static string SchTasksPath => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public async Task RegisterAsync(TimeOnly time)
    {
        var exe = Environment.ProcessPath ?? throw new ScheduledTaskException("アプリの場所が分かりません。");
        var userId = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var xml = ScheduledTaskXml.Build(exe, time, DateOnly.FromDateTime(DateTime.Now), userId);
        var file = Path.Combine(AppPaths.TempRoot, $"task-{Guid.NewGuid():N}.xml");
        try
        {
            Directory.CreateDirectory(AppPaths.TempRoot);
            await File.WriteAllTextAsync(file, xml, Encoding.Unicode).ConfigureAwait(false);
            await RunAsync(["/Create", "/TN", ScheduledTaskXml.TaskName, "/XML", file, "/F"]).ConfigureAwait(false);
            AppLog.Info("Schedule", $"予約を登録しました（毎日 {ScheduleTimeText(time)}）: {exe}");
        }
        catch (IOException ex)
        {
            throw new ScheduledTaskException("予約の一時ファイルを書けませんでした。", ex);
        }
        finally
        {
            try { File.Delete(file); } catch { /* 一時ファイルの削除失敗は無視 */ }
        }
    }

    public async Task UnregisterAsync()
    {
        if (!await ExistsAsync().ConfigureAwait(false))
        {
            return;
        }

        await RunAsync(["/Delete", "/TN", ScheduledTaskXml.TaskName, "/F"]).ConfigureAwait(false);
        AppLog.Info("Schedule", "予約を削除しました");
    }

    public Task RunNowAsync() => RunAsync(["/Run", "/TN", ScheduledTaskXml.TaskName]);

    private static async Task<bool> ExistsAsync()
    {
        try
        {
            await RunAsync(["/Query", "/TN", ScheduledTaskXml.TaskName]).ConfigureAwait(false);
            return true;
        }
        catch (ScheduledTaskException)
        {
            return false;
        }
    }

    private static async Task RunAsync(IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(SchTasksPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = ConsoleEncoding(),
            StandardErrorEncoding = ConsoleEncoding(),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new ScheduledTaskException("タスク スケジューラを起動できませんでした。");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ScheduledTaskException("タスク スケジューラを起動できませんでした。", ex);
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(Timeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* 終わっていれば無視 */ }
                throw new ScheduledTaskException("タスク スケジューラが 30 秒以内に応答しませんでした。");
            }

            var text = ((await output.ConfigureAwait(false)) + (await error.ConfigureAwait(false))).Trim();
            if (process.ExitCode != 0)
            {
                throw new ScheduledTaskException($"schtasks {arguments[0]} が失敗しました（終了コード {process.ExitCode}）: {text}");
            }
        }
    }

    private static Encoding ConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8;
        }
    }

    private static string ScheduleTimeText(TimeOnly time) => time.ToString("H:mm", CultureInfo.InvariantCulture);
}
