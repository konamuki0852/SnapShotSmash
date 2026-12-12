using System.IO;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Data;

namespace SmashSnapShot.Tests;

/// <summary>試合 DB のスキーマ作成・制約・版の扱いの検証（TC-16a, TC-16f）。</summary>
public sealed class LibraryDbTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));

    public LibraryDbTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        TestFolders.Delete(_dir);
    }

    [Fact]
    public void OpenInMemory_creates_current_schema_with_all_tables()
    {
        using var db = LibraryDb.OpenInMemory();

        Assert.Equal(LibraryDb.CurrentSchemaVersion, db.ReadSchemaVersion());
        using var connection = db.OpenConnection();
        Assert.Equal(
            ["app_meta", "matches", "recordings", "shorts", "split_log"],
            QueryStrings(connection, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;"));
    }

    [Theory]
    [InlineData("outcome", "'draw'")]
    [InlineData("gsp", "999999")]
    [InlineData("gsp", "100000000")]
    [InlineData("total_gsp", "999999")]
    [InlineData("total_gsp", "100000000")]
    [InlineData("favorite", "2")]
    [InlineData("shorted", "2")]
    [InlineData("outcome_source", "'guess'")]
    public void Matches_rejects_values_outside_constraints(string column, string literal)
    {
        using var db = LibraryDb.OpenInMemory();
        using var connection = db.OpenConnection();
        var recordingId = InsertRecording(connection, "C:\\rec\\a.mp4");

        var ex = Assert.Throws<SqliteException>(() => Execute(connection,
            $"INSERT INTO matches (recording_id, match_no, played_at, clip_path, {column}) " +
            $"VALUES ({recordingId}, 1, '2026-10-10T17:17:41', 'C:\\out\\a_001.mp4', {literal});"));
        Assert.Equal(19, ex.SqliteErrorCode); // SQLITE_CONSTRAINT
    }

    [Fact]
    public void Matches_rejects_duplicate_clip_path_and_unknown_recording()
    {
        using var db = LibraryDb.OpenInMemory();
        using var connection = db.OpenConnection();
        var recordingId = InsertRecording(connection, "C:\\rec\\a.mp4");
        InsertMatch(connection, recordingId, 1, "C:\\out\\a_001.mp4");

        Assert.Throws<SqliteException>(() => InsertMatch(connection, recordingId, 2, "C:\\out\\a_001.mp4"));
        Assert.Throws<SqliteException>(() => InsertMatch(connection, recordingId, 1, "C:\\out\\a_other.mp4"));
        Assert.Throws<SqliteException>(() => InsertMatch(connection, recordingId + 99, 1, "C:\\out\\b_001.mp4"));
    }

    [Fact]
    public void Deleting_recording_cascades_and_deleting_match_unlinks_shorts()
    {
        using var db = LibraryDb.OpenInMemory();
        using var connection = db.OpenConnection();
        var recordingId = InsertRecording(connection, "C:\\rec\\a.mp4");
        var keptMatch = InsertMatch(connection, recordingId, 1, "C:\\out\\a_001.mp4");
        var removedMatch = InsertMatch(connection, recordingId, 2, "C:\\out\\a_002.mp4");
        Execute(connection, $"INSERT INTO shorts (match_id, path) VALUES ({removedMatch}, 'C:\\short\\s.mp4');");

        Execute(connection, $"DELETE FROM matches WHERE id = {removedMatch};");
        Assert.Equal(["(null)"], QueryStrings(connection, "SELECT IFNULL(match_id, '(null)') FROM shorts;"));

        Execute(connection, $"DELETE FROM recordings WHERE id = {recordingId};");
        Assert.Empty(QueryStrings(connection, $"SELECT id FROM matches WHERE id = {keptMatch};"));
    }

    [Fact]
    public void OpenFile_creates_db_in_wal_mode_and_reopens_without_backup()
    {
        var path = Path.Combine(_dir, "library.db");

        using (var created = LibraryDb.OpenFile(path))
        using (var connection = created.OpenConnection())
        {
            InsertRecording(connection, "C:\\rec\\a.mp4");
            Assert.Equal(["wal"], QueryStrings(connection, "PRAGMA journal_mode;"));
        }

        using var reopened = LibraryDb.OpenFile(path);
        using var again = reopened.OpenConnection();
        Assert.Equal(["C:\\rec\\a.mp4"], QueryStrings(again, "SELECT path FROM recordings;"));
        Assert.Empty(Directory.GetFiles(_dir, "*.bak-*"));
    }

    [Fact]
    public void OpenFile_backs_up_then_migrates_older_version()
    {
        var path = Path.Combine(_dir, "library.db");
        using (var v1 = LibraryDb.OpenFile(path, [ReadV1Script()]))
        using (var connection = v1.OpenConnection())
        {
            InsertRecording(connection, "C:\\rec\\a.mp4");
        }

        LibraryDb.ReleaseFile(path);
        var v2Scripts = new[] { ReadV1Script(), "ALTER TABLE recordings ADD COLUMN note TEXT;" };
        using var migrated = LibraryDb.OpenFile(path, v2Scripts);

        Assert.Equal(2, migrated.ReadSchemaVersion());
        Assert.True(File.Exists(path + ".bak-v1"));
        using var backup = new SqliteConnection($"Data Source={path}.bak-v1;Mode=ReadOnly;Pooling=False"); // 後片付けでファイルを消せるようプールに残さない
        backup.Open();
        Assert.Equal(["1"], QueryStrings(backup, "PRAGMA user_version;"));
        Assert.Equal(["C:\\rec\\a.mp4"], QueryStrings(backup, "SELECT path FROM recordings;"));
    }

    [Fact]
    public void OpenFile_migrates_version_1_to_current_keeping_matches_and_shorts()
    {
        var path = Path.Combine(_dir, "library.db");
        using (var v1 = LibraryDb.OpenFile(path, [ReadV1Script()]))
        using (var connection = v1.OpenConnection())
        {
            var recordingId = InsertRecording(connection, "C:\\rec\\a.mp4");
            InsertMatch(connection, recordingId, 1, "C:\\out\\a_001.mp4");
            Execute(connection, "INSERT INTO shorts (match_id, path) VALUES (1, 'C:\\short\\a.mp4');");
        }

        LibraryDb.ReleaseFile(path);
        using var migrated = LibraryDb.OpenFile(path);

        Assert.Equal(4, migrated.ReadSchemaVersion());
        Assert.True(File.Exists(path + ".bak-v1"));
        using var connection2 = migrated.OpenConnection();
        // 版 2: 総合世界戦闘力は空、版 3: お気に入りは 0
        Assert.Equal(["C:\\out\\a_001.mp4||0"], QueryStrings(connection2, "SELECT clip_path || '|' || IFNULL(total_gsp, '') || '|' || favorite FROM matches;"));
        Assert.Equal(["C:\\short\\a.mp4|0"], QueryStrings(connection2, "SELECT path || '|' || favorite FROM shorts;"));
        Assert.Equal(["idx_matches_my_fighter"], QueryStrings(connection2, "SELECT name FROM sqlite_master WHERE name = 'idx_matches_my_fighter';"));
    }

    [Fact]
    public void OpenFile_migrates_version_3_copying_recordings_to_split_log()
    {
        var path = Path.Combine(_dir, "library.db");
        var scripts = new[] { ReadScript("V1.sql"), ReadScript("V2.sql"), ReadScript("V3.sql") };
        using (var v3 = LibraryDb.OpenFile(path, scripts))
        using (var connection = v3.OpenConnection())
        {
            var a = InsertRecording(connection, "C:\\rec\\a.mp4");
            Execute(connection, $"UPDATE recordings SET file_mtime = '2026-10-10T18:00:00' WHERE id = {a};");
            InsertMatch(connection, a, 1, "C:\\out\\a_001.mp4");
            InsertMatch(connection, a, 2, "C:\\out\\a_002.mp4");
            InsertRecording(connection, "C:\\rec\\no-mtime.mp4"); // 更新日時の分からない録画は写さない
        }

        LibraryDb.ReleaseFile(path);
        using var migrated = LibraryDb.OpenFile(path);

        Assert.Equal(4, migrated.ReadSchemaVersion());
        Assert.True(File.Exists(path + ".bak-v3"));
        using var connection2 = migrated.OpenConnection();
        Assert.Equal(["C:\\rec\\a.mp4|2026-10-10T18:00:00|manual|2"],
            QueryStrings(connection2, "SELECT path || '|' || file_mtime || '|' || source || '|' || matches FROM split_log;"));
    }

    [Fact]
    public void Split_log_rejects_unknown_source_and_negative_matches()
    {
        using var db = LibraryDb.OpenInMemory();
        using var connection = db.OpenConnection();

        Assert.Throws<SqliteException>(() => Execute(connection,
            "INSERT INTO split_log (path, file_mtime, split_at, source) VALUES ('a', '2026-10-10T18:00:00', '2026-10-10T18:00:00', 'auto');"));
        Assert.Throws<SqliteException>(() => Execute(connection,
            "INSERT INTO split_log (path, file_mtime, split_at, source, matches) VALUES ('a', '2026-10-10T18:00:00', '2026-10-10T18:00:00', 'manual', -1);"));
    }

    [Fact]
    public void Shorts_rejects_favorite_other_than_0_or_1()
    {
        using var db = LibraryDb.OpenInMemory();
        using var connection = db.OpenConnection();

        var ex = Assert.Throws<SqliteException>(() => Execute(connection, "INSERT INTO shorts (path, favorite) VALUES ('C:\\short\\a.mp4', 2);"));
        Assert.Equal(19, ex.SqliteErrorCode); // SQLITE_CONSTRAINT
    }

    [Fact]
    public void OpenFile_refuses_newer_version()
    {
        var path = Path.Combine(_dir, "library.db");
        using (var db = LibraryDb.OpenFile(path))
        using (var connection = db.OpenConnection())
        {
            Execute(connection, "PRAGMA user_version = 99;");
        }

        LibraryDb.ReleaseFile(path);
        var ex = Assert.Throws<LibraryDbVersionException>(() => LibraryDb.OpenFile(path));
        Assert.Equal(99, ex.FileVersion);
        Assert.Equal(LibraryDb.CurrentSchemaVersion, ex.SupportedVersion);
    }

    private static string ReadScript(string name)
    {
        var assembly = typeof(LibraryDb).Assembly;
        using var stream = assembly.GetManifestResourceStream("Schema." + name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadV1Script()
    {
        var assembly = typeof(LibraryDb).Assembly;
        using var stream = assembly.GetManifestResourceStream("Schema.V1.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static long InsertRecording(SqliteConnection connection, string path)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO recordings (path, name, recorded_at, recorded_at_source) " +
            "VALUES ($path, 'a', '2026-10-10T17:17:41', 'creation_time') RETURNING id;";
        command.Parameters.AddWithValue("$path", path);
        return (long)command.ExecuteScalar()!;
    }

    private static long InsertMatch(SqliteConnection connection, long recordingId, int matchNo, string clipPath)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO matches (recording_id, match_no, played_at, clip_path) " +
            "VALUES ($recording, $no, '2026-10-10T17:20:00', $clip) RETURNING id;";
        command.Parameters.AddWithValue("$recording", recordingId);
        command.Parameters.AddWithValue("$no", matchNo);
        command.Parameters.AddWithValue("$clip", clipPath);
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static List<string> QueryStrings(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        }

        return values;
    }
}
