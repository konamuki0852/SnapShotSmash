using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Data;

/// <summary>ショートの件数（ショート一覧の状態の切替に出す）。</summary>
public readonly record struct ShortCounts(int All, int NotUploaded, int Uploaded);

/// <summary>
/// ショートの読み書き（PRC-08/10/12/17）。編集パラメータは持たず、ファイルと投稿状態だけを扱う。
/// </summary>
public sealed class ShortRepository(LibraryDb db)
{
    private const string ListSql = """
        SELECT s.id, s.match_id, s.path, s.thumb_path, s.uploaded, s.uploaded_at, s.video_url, s.created_at,
               m.opponent_fighter, m.outcome, s.favorite
        FROM shorts s LEFT JOIN matches m ON m.id = s.match_id
        WHERE $filter = 0 OR ($filter = 1 AND s.uploaded = 0) OR ($filter = 2 AND s.uploaded = 1)
        ORDER BY s.created_at DESC, s.id DESC;
        """;

    /// <summary>
    /// ショートを登録し、元の試合があればショート化済みにする（1 トランザクション）。同じパスがあれば元の試合だけ付け替える。
    /// </summary>
    /// <returns>ショートの ID。</returns>
    public long Add(long? matchId, string path, string? thumbPath, DateTime createdAt, bool uploaded = false)
    {
        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var id = Add(connection, transaction, matchId, path, thumbPath, createdAt, uploaded);
        transaction.Commit();
        return id;
    }

    /// <summary>呼び出し側のトランザクションの中でショートを登録する。</summary>
    internal static long Add(SqliteConnection connection, SqliteTransaction transaction, long? matchId, string path,
        string? thumbPath, DateTime createdAt, bool uploaded)
    {
        long id;
        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO shorts (match_id, path, thumb_path, uploaded, created_at)
                VALUES ($match, $path, $thumb, $uploaded, $created)
                ON CONFLICT (path) DO UPDATE SET
                  match_id = COALESCE(excluded.match_id, match_id), thumb_path = COALESCE(excluded.thumb_path, thumb_path)
                RETURNING id;
                """;
            DbValues.Add(insert, "$match", matchId);
            insert.Parameters.AddWithValue("$path", path);
            DbValues.Add(insert, "$thumb", thumbPath);
            insert.Parameters.AddWithValue("$uploaded", uploaded ? 1 : 0);
            insert.Parameters.AddWithValue("$created", DbValues.Time(createdAt));
            id = (long)insert.ExecuteScalar()!;
        }

        if (matchId is not null)
        {
            using var mark = connection.CreateCommand();
            mark.Transaction = transaction;
            mark.CommandText = "UPDATE matches SET shorted = 1 WHERE id = $match;";
            mark.Parameters.AddWithValue("$match", matchId);
            mark.ExecuteNonQuery();
        }

        return id;
    }

    /// <summary>投稿状態を変える。投稿済みにするときは日時と URL（アプリから投稿したとき）を残す。</summary>
    public void SetUploaded(long id, bool uploaded, DateTime? uploadedAt = null, string? videoUrl = null)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE shorts SET
              uploaded = $uploaded,
              uploaded_at = CASE WHEN $uploaded = 1 THEN $at END,
              video_url = CASE WHEN $uploaded = 1 THEN COALESCE($url, video_url) END
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$uploaded", uploaded ? 1 : 0);
        command.Parameters.AddWithValue("$at", DbValues.TimeOrNull(uploadedAt));
        DbValues.Add(command, "$url", videoUrl);
        command.ExecuteNonQuery();
    }

    /// <summary>ショートのお気に入りを付け外しする（FN-30。ファイルは触らない）。</summary>
    public void SetFavorite(long id, bool favorite)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE shorts SET favorite = $favorite WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$favorite", favorite ? 1 : 0);
        command.ExecuteNonQuery();
    }

    /// <summary>投稿状態で絞り込んだショートの一覧（新しい順）。</summary>
    public IReadOnlyList<ShortRecord> List(UploadFilter filter = UploadFilter.All)
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = ListSql;
        command.Parameters.AddWithValue("$filter", (int)filter);
        using var reader = command.ExecuteReader();
        var shorts = new List<ShortRecord>();
        while (reader.Read())
        {
            shorts.Add(new ShortRecord(
                Id: reader.GetInt64(0),
                MatchId: DbValues.NullableLong(reader, 1),
                Path: reader.GetString(2),
                ThumbPath: DbValues.NullableString(reader, 3),
                Uploaded: reader.GetInt64(4) == 1,
                UploadedAt: DbValues.NullableTime(reader, 5),
                VideoUrl: DbValues.NullableString(reader, 6),
                CreatedAt: DbValues.ParseTime(reader.GetString(7)),
                OpponentFighter: DbValues.NullableString(reader, 8),
                Outcome: WinLoseParsing.FromToken(DbValues.NullableString(reader, 9)),
                Favorite: reader.GetInt64(10) == 1));
        }

        return shorts;
    }

    /// <summary>状態ごとの件数。</summary>
    public ShortCounts Count()
    {
        using var connection = db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*), COALESCE(SUM(uploaded = 0), 0), COALESCE(SUM(uploaded = 1), 0) FROM shorts;";
        using var reader = command.ExecuteReader();
        reader.Read();
        return new ShortCounts(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    /// <summary>
    /// ショートを一覧から外す（ファイルは触らない）。元の試合に紐づくショートが無くなったら、その試合のショート化済みを外す。
    /// </summary>
    public void Remove(long id)
    {
        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = """
                UPDATE matches SET shorted = 0
                WHERE id = (SELECT match_id FROM shorts WHERE id = $id)
                  AND NOT EXISTS (SELECT 1 FROM shorts o WHERE o.match_id = matches.id AND o.id <> $id);
                DELETE FROM shorts WHERE id = $id;
                """;
            delete.Parameters.AddWithValue("$id", id);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
    }
}
