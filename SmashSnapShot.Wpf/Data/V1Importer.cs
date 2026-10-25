using System.Text.Json;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Data;

/// <summary>v1.x 取り込み・再構築の結果。</summary>
/// <param name="Matches">登録した試合の数。</param>
/// <param name="Shorts">登録したショートの数。</param>
/// <param name="Missing">ファイルが見つからず取り込めなかった数。</param>
/// <param name="Skipped">すでに登録済みで飛ばした数。</param>
/// <param name="DateFallbacks">録画日を名前から決められず、ファイルの日時で代用した試合の数。</param>
public sealed record V1ImportSummary(int Matches, int Shorts, int Missing, int Skipped, int DateFallbacks);

/// <summary>
/// v1.x の登録情報（ENT-06）とファイル名から試合・ショートを組み立てて試合 DB に入れる（PRC-20・FN-29）。
/// ファイルの移動・改名・削除はしない。settings.json も書き換えない（NFR-10）。全件を 1 トランザクションで登録する。
/// </summary>
public sealed class V1Importer(LibraryDb db)
{
    /// <summary>取り込みの完了日時を記録する管理情報のキー。</summary>
    public const string CompletedKey = "v1_import_completed_at";

    /// <summary>取り込みの要約（JSON）を記録する管理情報のキー。</summary>
    public const string SummaryKey = "v1_import_summary";

    /// <summary>この DB で v1.x 取り込みを済ませたか。</summary>
    public bool IsCompleted => db.GetMeta(CompletedKey) is not null;

    /// <summary>v1.x の登録情報を取り込む（起動時に 1 回）。</summary>
    /// <param name="entries">settings.json の ManagedFiles。</param>
    /// <param name="lastWriteTime">ファイルの最終更新日時。ファイルが無ければ null を返す。</param>
    /// <param name="thumbnailFor">ファイルの永続サムネのパス。無ければ null。</param>
    /// <param name="now">取り込み日時（完了の記録に使う）。</param>
    public V1ImportSummary Import(IEnumerable<ManagedFileEntry> entries, Func<string, DateTime?> lastWriteTime,
        Func<string, string?> thumbnailFor, DateTime now)
    {
        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var summary = ImportCore(connection, transaction, entries, lastWriteTime, thumbnailFor, now);
        transaction.Commit();
        return summary;
    }

    /// <summary>
    /// 試合 DB を作り直す（設定の「試合データを再構築」）。先に DB を複製し、全件を消してから、登録情報と
    /// 保存ルート配下の動画から組み立て直す。ファイル名に無い情報（キャラ名・手修正の出所）は失われる。
    /// </summary>
    /// <param name="entries">settings.json の ManagedFiles。</param>
    /// <param name="cutFiles">保存ルートの「カット」配下にある動画。</param>
    /// <param name="shortFiles">保存ルートの「ショート」配下にある動画。</param>
    /// <param name="lastWriteTime">ファイルの最終更新日時。ファイルが無ければ null を返す。</param>
    /// <param name="thumbnailFor">ファイルの永続サムネのパス。無ければ null。</param>
    /// <param name="now">再構築の日時。</param>
    /// <param name="backupPath">作り直す前の DB の複製先。</param>
    public V1ImportSummary Rebuild(IEnumerable<ManagedFileEntry> entries, IEnumerable<string> cutFiles, IEnumerable<string> shortFiles,
        Func<string, DateTime?> lastWriteTime, Func<string, string?> thumbnailFor, DateTime now, string backupPath)
    {
        db.BackupTo(backupPath);

        var all = entries.ToList();
        var known = new HashSet<string>(all.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        all.AddRange(cutFiles.Where(known.Add).Select(p => new ManagedFileEntry { Path = p, Kind = ManagedFileKinds.Cut }));
        all.AddRange(shortFiles.Where(known.Add).Select(p => new ManagedFileEntry { Path = p, Kind = ManagedFileKinds.Short }));

        using var connection = db.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM shorts; DELETE FROM matches; DELETE FROM recordings; DELETE FROM app_meta;";
            clear.ExecuteNonQuery();
        }

        var summary = ImportCore(connection, transaction, all, lastWriteTime, thumbnailFor, now);
        transaction.Commit();
        return summary;
    }

    private static V1ImportSummary ImportCore(SqliteConnection connection, SqliteTransaction transaction,
        IEnumerable<ManagedFileEntry> entries, Func<string, DateTime?> lastWriteTime, Func<string, string?> thumbnailFor, DateTime now)
    {
        int matches = 0, shorts = 0, missing = 0, skipped = 0, dateFallbacks = 0;
        var unique = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Path))
            .GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        // 試合（カット）: 実体のあるものを録画名ごとにまとめる。
        var cuts = new List<(ManagedFileEntry Entry, V1NameParts Parts, DateTime LastWrite)>();
        foreach (var entry in unique.Where(e => e.Kind == ManagedFileKinds.Cut))
        {
            if (lastWriteTime(entry.Path) is not DateTime written)
            {
                missing++;
                continue;
            }

            if (Exists(connection, transaction, "SELECT 1 FROM matches WHERE clip_path = $path;", entry.Path))
            {
                skipped++;
                continue;
            }

            cuts.Add((entry, V1NameParser.Parse(entry.Path), written));
        }

        foreach (var group in cuts.GroupBy(c => c.Parts.RecordingName, StringComparer.Ordinal))
        {
            var fromName = RecordingDateResolver.TryParseNameTimestamp(group.Key, out var nameTime);
            var recordedAt = fromName ? nameTime : group.Min(c => c.LastWrite);
            if (!fromName)
            {
                dateFallbacks += group.Count();
            }

            var recording = new RecordingEntry(null, group.Key, recordedAt,
                fromName ? RecordingDateSource.FileName : RecordingDateSource.ClipFileTime);

            foreach (var (entry, parts, matchNo) in AssignNumbers(group.OrderBy(c => c.LastWrite).ToList()))
            {
                var outcome = WinLoseParsing.FromToken(entry.WinLose) ?? parts.Outcome;
                var gsp = entry.Gsp is long g && g is >= 1_000_000 and <= 99_999_999 ? g : parts.Gsp;
                var info = new MatchInfo(
                    Outcome: outcome,
                    OutcomeSource: outcome is null ? null : InfoSource.FileName,
                    Gsp: gsp,
                    GspSource: gsp is null ? null : InfoSource.FileName);
                var match = new MatchEntry(matchNo, null, null, null, recordedAt, entry.Path, thumbnailFor(entry.Path), info, entry.Shorted);
                MatchRepository.SaveMatch(connection, transaction, recording, match);
                matches++;
            }
        }

        // ショート: 元の試合は分からないため、つながりなしで登録する。
        foreach (var entry in unique.Where(e => e.Kind == ManagedFileKinds.Short))
        {
            if (lastWriteTime(entry.Path) is not DateTime written)
            {
                missing++;
                continue;
            }

            if (Exists(connection, transaction, "SELECT 1 FROM shorts WHERE path = $path;", entry.Path))
            {
                skipped++;
                continue;
            }

            ShortRepository.Add(connection, transaction, null, entry.Path, thumbnailFor(entry.Path), written, entry.Uploaded);
            shorts++;
        }

        var summary = new V1ImportSummary(matches, shorts, missing, skipped, dateFallbacks);
        LibraryDb.SetMeta(connection, transaction, CompletedKey, DbValues.Time(now));
        LibraryDb.SetMeta(connection, transaction, SummaryKey, JsonSerializer.Serialize(summary));
        return summary;
    }

    /// <summary>
    /// 番号を決める。名前の番号が読めて重複しないものはそのまま、読めない・重複するものには最大の番号の次から順に振る。
    /// </summary>
    private static IEnumerable<(ManagedFileEntry Entry, V1NameParts Parts, int MatchNo)> AssignNumbers(
        IReadOnlyList<(ManagedFileEntry Entry, V1NameParts Parts, DateTime LastWrite)> group)
    {
        var used = new HashSet<int>();
        var numbered = new (ManagedFileEntry, V1NameParts, int?)[group.Count];
        for (var i = 0; i < group.Count; i++)
        {
            var no = group[i].Parts.MatchNo;
            numbered[i] = (group[i].Entry, group[i].Parts, no is int n && used.Add(n) ? n : null);
        }

        var next = used.Count == 0 ? 1 : used.Max() + 1;
        foreach (var (entry, parts, no) in numbered)
        {
            yield return (entry, parts, no ?? next++);
        }
    }

    private static bool Exists(SqliteConnection connection, SqliteTransaction transaction, string sql, string path)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // 呼び出し元の定数 SQL のみ（値はパラメータ）
        command.CommandText = sql;
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$path", path);
        return command.ExecuteScalar() is not null;
    }
}
