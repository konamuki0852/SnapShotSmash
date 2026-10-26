using System.Data.Common;
using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// アプリ全体で共有するもの（設定・試合 DB とリポジトリ・ジョブキュー）を持ち、起動処理を行う（PRC-21）。
/// DB を開けなくても起動は続け、<see cref="DbError"/> を画面で案内する（ERR-12。取り込み・ショート作成は DB が開けるまで使えない）。
/// </summary>
public sealed class AppHost : IDisposable
{
    /// <summary>v1.x 取り込みジョブの重複を防ぐキー。</summary>
    public const string V1ImportJobKey = "v1-import";

    private readonly Action _saveSettings;

    private AppHost(AppSettings settings, Action saveSettings, LibraryDb? db, Exception? dbError, JobQueue jobs)
    {
        Settings = settings;
        _saveSettings = saveSettings;
        Db = db;
        DbError = dbError;
        Jobs = jobs;
        if (db is not null)
        {
            Matches = new MatchRepository(db);
            Shorts = new ShortRepository(db);
            Stats = new StatsQuery(db);
            Importer = new V1Importer(db);
        }
    }

    public AppSettings Settings { get; }

    /// <summary>試合 DB。開けなかったときは null（<see cref="DbError"/> を見る）。</summary>
    public LibraryDb? Db { get; }

    /// <summary>試合 DB を開けなかった理由。</summary>
    public Exception? DbError { get; }

    public JobQueue Jobs { get; }

    public MatchRepository? Matches { get; }

    public ShortRepository? Shorts { get; }

    public StatsQuery? Stats { get; }

    public V1Importer? Importer { get; }

    /// <summary>保存ルートが未設定、または見つからない。</summary>
    public bool NeedsSaveRoot => string.IsNullOrWhiteSpace(Settings.SaveRoot) || !Directory.Exists(Settings.SaveRoot);

    /// <summary>
    /// 起動する。設定の検出プロファイルが未設定（v1.x の設定）なら引き継いで保存し、試合 DB を開く（無ければ作る・古ければ移行）。
    /// </summary>
    /// <param name="settings">読み込んだ設定。</param>
    /// <param name="saveSettings">設定を保存する処理（テストでは何もしない）。</param>
    /// <param name="dbPath">試合 DB のパス。</param>
    /// <param name="uiContext">ジョブの状態を中継する UI の同期コンテキスト。</param>
    public static AppHost Start(AppSettings settings, Action saveSettings, string dbPath, SynchronizationContext? uiContext)
    {
        if (settings.DetectionProfileToken is null)
        {
            settings.Profile = settings.Profile; // v1.x の値から決めたプロファイルを書き残す
            saveSettings();
        }

        LibraryDb? db = null;
        Exception? error = null;
        try
        {
            db = LibraryDb.OpenFile(dbPath);
        }
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
        {
            AppLog.Error("LibraryDb.Open", ex);
            error = ex;
        }

        return new AppHost(settings, saveSettings, db, error, new JobQueue(uiContext));
    }

    /// <summary>
    /// v1.x の登録情報があり、この DB でまだ取り込んでいなければ、取り込みジョブを投入して返す
    /// （それ以外と、取り込みが既に待機中・実行中のときは null）。結果は <see cref="V1ImportSummary"/>。
    /// </summary>
    public Job? StartV1ImportIfNeeded()
    {
        var importer = Importer;
        if (importer is null || Settings.ManagedFiles.Count == 0 || importer.IsCompleted)
        {
            return null;
        }

        var entries = Settings.ManagedFiles.ToList();
        try
        {
            return Jobs.Enqueue(JobKind.Import, "v1.x の取り込み", $"{entries.Count} 件", [V1ImportJobKey], _ =>
                Task.FromResult<object?>(importer.Import(entries, LastWriteTimeOrNull, ExistingThumbnailOrNull, DateTime.Now)));
        }
        catch (JobConflictException)
        {
            return null;
        }
    }

    /// <summary>初回ガイドで出す保存ルートの候補（v1.x の保存先から推定）。</summary>
    public string? SuggestSaveRoot() => SaveRootSuggestion.Suggest(
        Settings.ManagedFiles.Where(e => e.Kind == ManagedFileKinds.Cut).Select(e => e.Path),
        Settings.LastSaveFolder);

    /// <summary>設定を保存する（画面で変えた設定の反映）。</summary>
    public void SaveSettings() => _saveSettings();

    /// <summary>保存ルートを決めて設定に保存する。書き込めなければ <see cref="SaveRootUnavailableException"/>。</summary>
    public void SetSaveRoot(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new SaveRootUnavailableException(folder, ex.Message, ex);
        }

        Settings.SaveRoot = folder;
        _saveSettings();
    }

    public void Dispose()
    {
        Jobs.Dispose();
        Db?.Dispose();
    }

    private static DateTime? LastWriteTimeOrNull(string path) => File.Exists(path) ? File.GetLastWriteTime(path) : null;

    private static string? ExistingThumbnailOrNull(string path)
    {
        var thumb = ManagedThumbnailPaths.For(path);
        return File.Exists(thumb) ? thumb : null;
    }
}
