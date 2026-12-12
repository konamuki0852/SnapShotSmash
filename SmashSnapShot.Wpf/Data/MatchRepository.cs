using System.Text.Json;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Data;

/// <summary>
/// 録画・試合の読み書き（PRC-17）。SQL は固定の文字列だけを使い、条件の有無はパラメータで切り替える
/// （文字列から SQL を組み立てない＝注入の余地を作らない）。書き込みは 1 操作＝1 トランザクション。
/// </summary>
public sealed class MatchRepository(LibraryDb db)
{
    private const string SelectColumns = """
        SELECT m.id, m.recording_id, r.name, r.path, r.recorded_at, m.match_no, m.start_sec, m.end_sec, m.duration_sec,
               m.played_at, m.clip_path, m.thumb_path, m.outcome, m.outcome_source, m.gsp, m.gsp_source,
               m.my_fighter, m.opponent_fighter, m.fighter_source, m.shorted, m.updated_at, m.total_gsp, m.favorite
        FROM matches m JOIN recordings r ON r.id = m.recording_id
        """;

    private const string ListSql = SelectColumns + """

        WHERE ($from IS NULL OR m.played_at >= $from)
          AND ($to IS NULL OR m.played_at < $to)
          AND ($recording IS NULL OR m.recording_id = $recording)
          AND ($outcome = 0
               OR ($outcome = 1 AND m.outcome = 'win')
               OR ($outcome = 2 AND m.outcome = 'lose')
               OR ($outcome = 3 AND (m.outcome = 'unknown' OR m.outcome IS NULL)))
          AND ($short = 0 OR ($short = 1 AND m.shorted = 1) OR ($short = 2 AND m.shorted = 0))
          AND ($favorite = 0 OR m.favorite = 1)
          AND ($opponents IS NULL OR m.opponent_fighter IN (SELECT value FROM json_each($opponents)))
          AND ($search IS NULL
               OR m.opponent_fighter LIKE $search ESCAPE '\'
               OR m.my_fighter LIKE $search ESCAPE '\'
               OR r.name LIKE $search ESCAPE '\'
               OR ($date IS NOT NULL AND m.played_at LIKE $date))
        ORDER BY
          CASE WHEN $sort IN (2, 3) AND m.gsp IS NULL THEN 1 ELSE 0 END,
          CASE WHEN $sort = 2 THEN m.gsp END DESC,
          CASE WHEN $sort = 3 THEN m.gsp END ASC,
          CASE WHEN $sort = 1 THEN m.played_at END ASC,
          CASE WHEN $sort = 1 THEN m.match_no END ASC,
          m.played_at DESC, m.match_no DESC, m.id DESC;
        """;

    /// <summary>
    /// 試合を登録する（PRC-05 から 1 試合ずつ）。録画は path（無ければ録画名＋録画日時）で探して無ければ追加。
    /// 同じ試合ファイル、または同じ録画の同じ番号がすでにあれば、その行を新しい内容で更新する（ショート化済みは保つ）。
    /// </summary>
    /// <returns>試合の ID。</returns>
    public long SaveMatch(RecordingEntry recording, MatchEntry match)
    {
        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var matchId = SaveMatch(connection, transaction, recording, match);
        transaction.Commit();
        return matchId;
    }

    /// <summary>呼び出し側のトランザクションの中で試合を登録する（取り込みなど複数件を 1 トランザクションにまとめるとき）。</summary>
    internal static long SaveMatch(SqliteConnection connection, SqliteTransaction transaction, RecordingEntry recording, MatchEntry match)
    {
        var recordingId = GetOrAddRecording(connection, transaction, recording);
        return UpsertMatch(connection, transaction, recordingId, match);
    }

    /// <summary>ID で試合を読む。無ければ null。</summary>
    public MatchRecord? Get(long id)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = SelectColumns + "\nWHERE m.id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadMatch(reader) : null;
    }

    /// <summary>試合ファイルのパスで試合を読む。無ければ null。</summary>
    public MatchRecord? FindByClipPath(string clipPath)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = SelectColumns + "\nWHERE m.clip_path = $clip;";
        command.Parameters.AddWithValue("$clip", clipPath);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadMatch(reader) : null;
    }

    /// <summary>条件に合う試合を一覧する（SCR-16）。</summary>
    public IReadOnlyList<MatchRecord> List(MatchQuery query)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = ListSql;
        command.Parameters.AddWithValue("$from", DbValues.TimeOrNull(query.From));
        command.Parameters.AddWithValue("$to", DbValues.TimeOrNull(query.To));
        command.Parameters.AddWithValue("$recording", DbValues.Value(query.RecordingId));
        command.Parameters.AddWithValue("$outcome", (int)query.Outcome);
        command.Parameters.AddWithValue("$short", (int)query.Short);
        command.Parameters.AddWithValue("$favorite", query.FavoritesOnly ? 1 : 0);
        command.Parameters.AddWithValue("$opponents",
            query.Opponents is { Count: > 0 } opponents ? JsonSerializer.Serialize(opponents) : DBNull.Value);
        command.Parameters.AddWithValue("$search", DbValues.Value(DbValues.ContainsPattern(query.Search)));
        command.Parameters.AddWithValue("$date", DbValues.Value(DbValues.DatePattern(query.Search)));
        command.Parameters.AddWithValue("$sort", (int)query.Sort);

        using var reader = command.ExecuteReader();
        var matches = new List<MatchRecord>();
        while (reader.Read())
        {
            matches.Add(ReadMatch(reader));
        }

        return matches;
    }

    /// <summary>最近試合を保存した録画（最後に保存した日時の新しい順。SCR-14 の「最近の取り込み」）。</summary>
    /// <param name="since">この日時以降に保存した録画だけ。</param>
    /// <param name="limit">最大件数。</param>
    public IReadOnlyList<RecentRecording> RecentRecordings(DateTime since, int limit)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.id, r.path, r.name, r.size_bytes, r.duration_sec, MAX(m.created_at) AS saved_at, COUNT(*),
                   COALESCE(SUM(m.outcome = 'win'), 0), COALESCE(SUM(m.outcome = 'lose'), 0)
            FROM recordings r JOIN matches m ON m.recording_id = r.id
            GROUP BY r.id
            HAVING MAX(m.created_at) >= $since
            ORDER BY saved_at DESC, r.id DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$since", DbValues.Time(since));
        command.Parameters.AddWithValue("$limit", limit);

        using var reader = command.ExecuteReader();
        var recordings = new List<RecentRecording>();
        while (reader.Read())
        {
            recordings.Add(new RecentRecording(
                Id: reader.GetInt64(0),
                Path: DbValues.NullableString(reader, 1),
                Name: reader.GetString(2),
                SizeBytes: DbValues.NullableLong(reader, 3),
                DurationSec: DbValues.NullableDouble(reader, 4),
                SavedAt: DbValues.ParseTime(reader.GetString(5)),
                Matches: reader.GetInt32(6),
                Wins: reader.GetInt32(7),
                Losses: reader.GetInt32(8)));
        }

        return recordings;
    }

    /// <summary>元の録画のパスで、試合 DB にある録画を探す（同じ録画の取り込み直しを見分ける）。無ければ null。</summary>
    public StoredRecording? FindRecording(string path)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, file_mtime FROM recordings WHERE path = $path;";
        command.Parameters.AddWithValue("$path", path);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new StoredRecording(reader.GetInt64(0), DbValues.NullableTime(reader, 1)) : null;
    }

    /// <summary>
    /// 指定の日時より前に行った、指定の自分キャラの試合のうち、世界戦闘力が分かっている直近の値
    /// （PRC-13。録画の中で読めなかった試合に使う。世界戦闘力はキャラごとの値なので別キャラの値は返さない）。無ければ null。
    /// </summary>
    public long? LatestGsp(DateTime before, string myFighter)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT gsp FROM matches WHERE my_fighter = $fighter AND gsp IS NOT NULL AND played_at < $before
            ORDER BY played_at DESC, match_no DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$fighter", myFighter);
        command.Parameters.AddWithValue("$before", DbValues.Time(before));
        return command.ExecuteScalar() is long gsp ? gsp : null;
    }

    /// <summary>指定の日時より前に行った試合のうち、総合世界戦闘力が分かっている直近の値（PRC-13）。無ければ null。</summary>
    public long? LatestTotalGsp(DateTime before)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT total_gsp FROM matches WHERE total_gsp IS NOT NULL AND played_at < $before
            ORDER BY played_at DESC, match_no DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$before", DbValues.Time(before));
        return command.ExecuteScalar() is long total ? total : null;
    }

    /// <summary>試合のお気に入りを付け外しする（FN-30。ファイル名・更新日時は変えない）。</summary>
    public void SetFavorite(long id, bool favorite)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE matches SET favorite = $favorite WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$favorite", favorite ? 1 : 0);
        command.ExecuteNonQuery();
    }

    /// <summary>試合の総数（左ナビのバッジ）。</summary>
    public int Count()
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM matches;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 試合情報と試合ファイルのパスを更新する（手修正・再判定。ファイルの改名は呼び出し側が先に済ませる）。
    /// </summary>
    public void UpdateInfo(long id, string clipPath, MatchInfo info, DateTime updatedAt)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE matches SET
              clip_path = $clip, outcome = $outcome, outcome_source = $outcome_source, gsp = $gsp, gsp_source = $gsp_source, total_gsp = $total_gsp,
              my_fighter = $my, opponent_fighter = $opponent, fighter_source = $fighter_source, updated_at = $updated
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$clip", clipPath);
        AddInfo(command, info);
        command.Parameters.AddWithValue("$updated", DbValues.Time(updatedAt));
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException($"試合（ID {id}）が見つかりません。");
        }
    }

    /// <summary>サムネのパスを更新する（一覧表示時に作り直したとき）。</summary>
    public void UpdateThumbPath(long id, string? thumbPath)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE matches SET thumb_path = $thumb WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$thumb", DbValues.Value(thumbPath));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// 試合をライブラリから外す（ファイルは触らない）。試合が 0 件になった録画も消す。紐づくショートは元の試合なしになる。
    /// </summary>
    public void Remove(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM matches WHERE id IN (SELECT value FROM json_each($ids));";
            delete.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
            delete.ExecuteNonQuery();
        }

        using (var cleanup = connection.CreateCommand())
        {
            cleanup.Transaction = transaction;
            cleanup.CommandText = "DELETE FROM recordings WHERE id NOT IN (SELECT DISTINCT recording_id FROM matches);";
            cleanup.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// 分割の記録（ENT-13）を書く。同じパスは上書きする（分割し直し）。日時は秒までで持つ。
    /// </summary>
    public void MarkSplit(string path, DateTime fileModifiedAt, SplitSource source, int matchCount, DateTime splitAt)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO split_log (path, file_mtime, split_at, source, matches)
            VALUES ($path, $mtime, $at, $source, $matches)
            ON CONFLICT (path) DO UPDATE SET
              file_mtime = excluded.file_mtime, split_at = excluded.split_at, source = excluded.source, matches = excluded.matches;
            """;
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$mtime", DbValues.Time(fileModifiedAt));
        command.Parameters.AddWithValue("$at", DbValues.Time(splitAt));
        command.Parameters.AddWithValue("$source", source == SplitSource.Scheduled ? "scheduled" : "manual");
        command.Parameters.AddWithValue("$matches", Math.Max(0, matchCount));
        command.ExecuteNonQuery();
    }

    /// <summary>分割の記録（ENT-13）を全部読む（自動分割の対象を選ぶとき。録画の数は多くても数千）。</summary>
    public IReadOnlyList<SplitRecord> SplitRecords()
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path, file_mtime FROM split_log;";
        using var reader = command.ExecuteReader();
        var records = new List<SplitRecord>();
        while (reader.Read())
        {
            records.Add(new SplitRecord(reader.GetString(0), DbValues.ParseTime(reader.GetString(1))));
        }

        return records;
    }

    private static long GetOrAddRecording(SqliteConnection connection, SqliteTransaction transaction, RecordingEntry recording)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (recording.Path is not null)
        {
            command.CommandText = """
                INSERT INTO recordings (path, name, recorded_at, recorded_at_source, duration_sec, size_bytes, file_mtime)
                VALUES ($path, $name, $recorded_at, $source, $duration, $size, $mtime)
                ON CONFLICT (path) DO UPDATE SET
                  duration_sec = COALESCE(excluded.duration_sec, duration_sec),
                  size_bytes = COALESCE(excluded.size_bytes, size_bytes),
                  file_mtime = COALESCE(excluded.file_mtime, file_mtime)
                RETURNING id;
                """;
        }
        else
        {
            // 元動画の分からない録画（v1.x から移したもの）は、録画名と録画日時が同じものを同じ録画とみなす。
            command.CommandText =
                "SELECT id FROM recordings WHERE path IS NULL AND name = $name AND recorded_at = $recorded_at LIMIT 1;";
            command.Parameters.AddWithValue("$name", recording.Name);
            command.Parameters.AddWithValue("$recorded_at", DbValues.Time(recording.RecordedAt));
            if (command.ExecuteScalar() is long existing)
            {
                return existing;
            }

            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO recordings (path, name, recorded_at, recorded_at_source, duration_sec, size_bytes, file_mtime)
                VALUES ($path, $name, $recorded_at, $source, $duration, $size, $mtime)
                RETURNING id;
                """;
        }

        DbValues.Add(command, "$path", recording.Path);
        command.Parameters.AddWithValue("$name", recording.Name);
        command.Parameters.AddWithValue("$recorded_at", DbValues.Time(recording.RecordedAt));
        command.Parameters.AddWithValue("$source", RecordingDateResolver.ToToken(recording.RecordedAtSource));
        DbValues.Add(command, "$duration", recording.DurationSec);
        DbValues.Add(command, "$size", recording.SizeBytes);
        command.Parameters.AddWithValue("$mtime", DbValues.TimeOrNull(recording.FileModifiedAt));
        return (long)command.ExecuteScalar()!;
    }

    private static long UpsertMatch(SqliteConnection connection, SqliteTransaction transaction, long recordingId, MatchEntry match)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO matches (recording_id, match_no, start_sec, end_sec, duration_sec, played_at, clip_path, thumb_path,
                                 outcome, outcome_source, gsp, gsp_source, my_fighter, opponent_fighter, fighter_source,
                                 total_gsp, shorted, created_at, updated_at)
            VALUES ($recording, $no, $start, $end, $duration, $played, $clip, $thumb,
                    $outcome, $outcome_source, $gsp, $gsp_source, $my, $opponent, $fighter_source,
                    $total_gsp, $shorted, $now, $now)
            ON CONFLICT (clip_path) DO UPDATE SET
              recording_id = excluded.recording_id, match_no = excluded.match_no, start_sec = excluded.start_sec,
              end_sec = excluded.end_sec, duration_sec = excluded.duration_sec, played_at = excluded.played_at,
              thumb_path = excluded.thumb_path, outcome = excluded.outcome, outcome_source = excluded.outcome_source,
              gsp = excluded.gsp, gsp_source = excluded.gsp_source, total_gsp = excluded.total_gsp,
              my_fighter = excluded.my_fighter,
              opponent_fighter = excluded.opponent_fighter, fighter_source = excluded.fighter_source,
              shorted = MAX(shorted, excluded.shorted), updated_at = excluded.updated_at
            ON CONFLICT (recording_id, match_no) DO UPDATE SET
              clip_path = excluded.clip_path, start_sec = excluded.start_sec, end_sec = excluded.end_sec,
              duration_sec = excluded.duration_sec, played_at = excluded.played_at, thumb_path = excluded.thumb_path,
              outcome = excluded.outcome, outcome_source = excluded.outcome_source, gsp = excluded.gsp,
              gsp_source = excluded.gsp_source, total_gsp = excluded.total_gsp, my_fighter = excluded.my_fighter,
              opponent_fighter = excluded.opponent_fighter, fighter_source = excluded.fighter_source,
              shorted = MAX(shorted, excluded.shorted), updated_at = excluded.updated_at
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$recording", recordingId);
        command.Parameters.AddWithValue("$no", match.MatchNo);
        DbValues.Add(command, "$start", match.StartSec);
        DbValues.Add(command, "$end", match.EndSec);
        DbValues.Add(command, "$duration", match.DurationSec);
        command.Parameters.AddWithValue("$played", DbValues.Time(match.PlayedAt));
        command.Parameters.AddWithValue("$clip", match.ClipPath);
        DbValues.Add(command, "$thumb", match.ThumbPath);
        AddInfo(command, match.Info);
        command.Parameters.AddWithValue("$shorted", match.Shorted ? 1 : 0);
        command.Parameters.AddWithValue("$now", DbValues.Time(DateTime.Now));
        return (long)command.ExecuteScalar()!;
    }

    private static void AddInfo(SqliteCommand command, MatchInfo info)
    {
        DbValues.Add(command, "$outcome", DbValues.OutcomeToken(info.Outcome));
        DbValues.Add(command, "$outcome_source", DbValues.SourceToken(info.OutcomeSource));
        DbValues.Add(command, "$gsp", info.Gsp);
        DbValues.Add(command, "$gsp_source", DbValues.SourceToken(info.GspSource));
        DbValues.Add(command, "$total_gsp", info.TotalGsp);
        DbValues.Add(command, "$my", info.MyFighter);
        DbValues.Add(command, "$opponent", info.OpponentFighter);
        DbValues.Add(command, "$fighter_source", DbValues.SourceToken(info.FighterSource));
    }

    private static MatchRecord ReadMatch(SqliteDataReader r) => new(
        Id: r.GetInt64(0),
        RecordingId: r.GetInt64(1),
        RecordingName: r.GetString(2),
        RecordingPath: DbValues.NullableString(r, 3),
        RecordedAt: DbValues.ParseTime(r.GetString(4)),
        MatchNo: r.GetInt32(5),
        StartSec: DbValues.NullableDouble(r, 6),
        EndSec: DbValues.NullableDouble(r, 7),
        DurationSec: DbValues.NullableDouble(r, 8),
        PlayedAt: DbValues.ParseTime(r.GetString(9)),
        ClipPath: r.GetString(10),
        ThumbPath: DbValues.NullableString(r, 11),
        Info: new MatchInfo(
            Outcome: WinLoseParsing.FromToken(DbValues.NullableString(r, 12)),
            OutcomeSource: DbValues.ParseSource(DbValues.NullableString(r, 13)),
            Gsp: DbValues.NullableLong(r, 14),
            GspSource: DbValues.ParseSource(DbValues.NullableString(r, 15)),
            MyFighter: DbValues.NullableString(r, 16),
            OpponentFighter: DbValues.NullableString(r, 17),
            FighterSource: DbValues.ParseSource(DbValues.NullableString(r, 18)),
            TotalGsp: DbValues.NullableLong(r, 21)),
        Shorted: r.GetInt64(19) == 1,
        UpdatedAt: DbValues.ParseTime(r.GetString(20)),
        Favorite: r.GetInt64(22) == 1);
}
