using System.Data.Common;
using System.IO;
using System.Reflection;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Data;

/// <summary>
/// 試合 DB（<c>library.db</c>・SQLite）の入口（ENT-09〜13・方式・構成設計書 §4.5）。
/// 開くときにスキーマ版（<c>PRAGMA user_version</c>）を確かめ、無ければ作成、古ければバックアップしてから移行する。
/// 接続は操作ごとに <see cref="OpenConnection"/> で開閉する（プールに任せる）。
/// </summary>
public sealed class LibraryDb : IDisposable
{
    /// <summary>このアプリが扱うスキーマ版。</summary>
    public const int CurrentSchemaVersion = 4;

    /// <summary>試合 DB の既定の場所（<c>%APPDATA%\SmashSnapShot\library.db</c>）。</summary>
    public static string DefaultPath => Path.Combine(AppPaths.AppDataDir, "library.db");

    // 版 n → n+1 へ上げる SQL を順に並べたもの（[0] が版 0→1＝新規作成）。
    private static readonly IReadOnlyList<string> SchemaScripts = [LoadScript("V1.sql"), LoadScript("V2.sql"), LoadScript("V3.sql"), LoadScript("V4.sql")];

    private readonly SqliteConnection? _keepAlive;

    private LibraryDb(string connectionString, string? filePath, SqliteConnection? keepAlive)
    {
        ConnectionString = connectionString;
        FilePath = filePath;
        _keepAlive = keepAlive;
    }

    /// <summary>接続文字列（外部キー有効）。</summary>
    public string ConnectionString { get; }

    /// <summary>DB ファイルのパス。インメモリなら null。</summary>
    public string? FilePath { get; }

    /// <summary>
    /// ファイルの試合 DB を開く（無ければ作成）。版が新しすぎる場合は <see cref="LibraryDbVersionException"/>。
    /// </summary>
    public static LibraryDb OpenFile(string path) => OpenFile(path, SchemaScripts);

    /// <summary>移行スクリプトを差し替えて開く（テスト用）。</summary>
    internal static LibraryDb OpenFile(string path, IReadOnlyList<string> schemaScripts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var connectionString = BuildConnectionString(path, SqliteOpenMode.ReadWriteCreate, SqliteCacheMode.Default);
        var db = new LibraryDb(connectionString, path, keepAlive: null);
        db.EnsureSchema(schemaScripts);
        return db;
    }

    /// <summary>
    /// インメモリの試合 DB を開く（テスト用）。破棄するまで内容を保つ。
    /// </summary>
    public static LibraryDb OpenInMemory() => OpenInMemory(SchemaScripts);

    internal static LibraryDb OpenInMemory(IReadOnlyList<string> schemaScripts)
    {
        var name = "library-" + Guid.NewGuid().ToString("N");
        var connectionString = BuildConnectionString(name, SqliteOpenMode.Memory, SqliteCacheMode.Shared);

        // 共有キャッシュのインメモリ DB は最後の接続が閉じると消えるため、破棄まで 1 本開いておく。
        var keepAlive = new SqliteConnection(connectionString);
        keepAlive.Open();
        var db = new LibraryDb(connectionString, filePath: null, keepAlive);
        db.EnsureSchema(schemaScripts);
        return db;
    }

    /// <summary>接続を開いて返す（外部キー有効・ロック待ち 5 秒）。呼び出し側で破棄する。</summary>
    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    /// <summary>現在のスキーマ版を読む。</summary>
    public int ReadSchemaVersion()
    {
        using var connection = OpenConnection();
        return ReadUserVersion(connection);
    }

    /// <summary>DB の複製を作る（再構築の前など）。</summary>
    public void BackupTo(string backupPath)
    {
        using var connection = OpenConnection();
        Backup(connection, backupPath);
    }

    /// <summary>管理情報（ENT-12）を読む。無ければ null。</summary>
    public string? GetMeta(string key)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = $key;";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>管理情報（ENT-12）を書く（取り込みの案内を出したか等）。</summary>
    public void SetMeta(string key, string value)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        SetMeta(connection, transaction, key, value);
        transaction.Commit();
    }

    /// <summary>呼び出し側のトランザクションの中で管理情報（ENT-12）を書く。</summary>
    internal static void SetMeta(SqliteConnection connection, SqliteTransaction transaction, string key, string value)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO app_meta (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value;";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _keepAlive?.Dispose();
        // プールに残った接続がファイルをつかんだままにならないよう解放する。
        using var probe = new SqliteConnection(ConnectionString);
        SqliteConnection.ClearPool(probe);
    }

    /// <summary>
    /// <c>OpenFile</c> で開いたファイルについて、プールに残った接続を解放する（ファイルを移動・削除する前に）。
    /// 全プールを空にする <c>ClearAllPools</c> は、同じプロセスで別の DB を使っている接続まで閉じてしまうので使わない。
    /// </summary>
    public static void ReleaseFile(string path)
    {
        using var probe = new SqliteConnection(BuildConnectionString(path, SqliteOpenMode.ReadWriteCreate, SqliteCacheMode.Default));
        SqliteConnection.ClearPool(probe);
    }

    private void EnsureSchema(IReadOnlyList<string> schemaScripts)
    {
        using var connection = OpenConnection();
        var current = ReadUserVersion(connection);
        var target = schemaScripts.Count;

        if (current > target)
        {
            throw new LibraryDbVersionException(current, target);
        }

        if (current == target)
        {
            return;
        }

        // 既存の DB を上げるときは、失敗に備えて先に複製を残す（新規作成時は不要）。
        if (current > 0 && FilePath is not null)
        {
            Backup(connection, FilePath + $".bak-v{current}");
        }

        using (var transaction = connection.BeginTransaction())
        {
            for (var version = current; version < target; version++)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
#pragma warning disable CA2100 // 埋め込みリソースのスキーマ定義（外部入力を含まない）
                command.CommandText = schemaScripts[version] + $"\nPRAGMA user_version = {version + 1};";
#pragma warning restore CA2100
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        if (FilePath is not null && current == 0)
        {
            // WAL は DB ファイルに記録される設定なので、作成時に一度だけ切り替える。
            using var wal = connection.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            wal.ExecuteNonQuery();
        }
    }

    private static void Backup(SqliteConnection source, string backupPath)
    {
        using var destination = new SqliteConnection(
            BuildConnectionString(backupPath, SqliteOpenMode.ReadWriteCreate, SqliteCacheMode.Default));
        destination.Open();
        source.BackupDatabase(destination);
        destination.Close();
        SqliteConnection.ClearPool(destination);
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string BuildConnectionString(string dataSource, SqliteOpenMode mode, SqliteCacheMode cache) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = dataSource,
            Mode = mode,
            Cache = cache,
            ForeignKeys = true,
        }.ToString();

    private static string LoadScript(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Schema." + fileName)
            ?? throw new InvalidOperationException($"スキーマ定義 {fileName} が埋め込まれていません。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// 試合 DB の版がこのアプリより新しい（新しいアプリで作った DB を古いアプリで開いた）ことを表す（ERR-12）。
/// DB の例外（<see cref="DbException"/>）として扱えるよう派生させる。
/// </summary>
public sealed class LibraryDbVersionException(int fileVersion, int supportedVersion)
    : DbException($"試合データの版（{fileVersion}）がこのアプリの対応版（{supportedVersion}）より新しいため開けません。")
{
    /// <summary>DB ファイルの版。</summary>
    public int FileVersion { get; } = fileVersion;

    /// <summary>このアプリが扱える版。</summary>
    public int SupportedVersion { get; } = supportedVersion;
}
