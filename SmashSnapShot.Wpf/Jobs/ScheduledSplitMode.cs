using System.Data.Common;
using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 自動分割モード（<c>--scheduled-split</c> で起動したとき。PRC-23・方式・構成設計書 §4.6）。窓を出さずに 1 回分割して終える。
/// 名前付き Mutex で自動分割どうしの重なりを防ぐ（画面ありの起動とは同時に動いてよい）。
/// </summary>
public static class ScheduledSplitMode
{
    /// <summary>自動分割の多重起動の防止に使う Mutex の名前。</summary>
    public const string MutexName = @"Local\SmashSnapShot.ScheduledSplit";

    /// <summary>起動引数に自動分割モードの指定があるか（大文字小文字を区別しない）。</summary>
    public static bool IsRequested(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, ScheduledTaskXml.Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>自動分割が今動いているか（Mutex があるか。画面側の一時ファイルの掃除の可否に使う）。</summary>
    public static bool IsRunning()
    {
        if (Mutex.TryOpenExisting(MutexName, out var mutex))
        {
            mutex.Dispose();
            return true;
        }

        return false;
    }

    /// <summary>
    /// 1 回分割する。戻り値は終了コード（0＝最後まで処理した・前回がまだ動いていた、1＝前提不足・途中で止めた）。
    /// Mutex は取ったスレッドで放す必要があるので、同期コンテキストの無いスレッドで呼び、最後まで待つ。
    /// </summary>
    public static int Run()
    {
        using var mutex = new Mutex(initiallyOwned: false, MutexName);
        bool owned;
        try
        {
            owned = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            owned = true; // 前回が異常終了した。引き継いで動く
        }

        if (!owned)
        {
            AppLog.Info("Schedule", "前回の自動分割がまだ動いているので何もしません");
            return 0;
        }

        try
        {
            var settings = AppSettings.Instance; // 読むだけ（保存しない）
            LibraryDb? db = null;
            string? dbProblem = null;
            try
            {
                db = LibraryDb.OpenFile(LibraryDb.DefaultPath);
            }
            catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Schedule LibraryDb.Open", ex);
                dbProblem = FriendlyError.Describe(ex).Summary;
            }

            using (db)
            {
                var runner = new ScheduledSplitRunner(settings, db is null ? null : new MatchRepository(db), dbProblem);
                var status = runner.RunAsync().GetAwaiter().GetResult();
                return status.Problem is null ? 0 : 1;
            }
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
