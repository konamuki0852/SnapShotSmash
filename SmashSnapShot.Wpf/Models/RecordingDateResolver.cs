using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>録画日時をどこから決めたか（試合 DB の recordings.recorded_at_source）。</summary>
public enum RecordingDateSource
{
    /// <summary>元動画の作成日時（通常。録画ソフトはファイル作成＝録画開始）。</summary>
    CreationTime,

    /// <summary>元動画の最終更新日時（コピーで作成日時が変わり、名前からも分からないとき）。</summary>
    LastWriteTime,

    /// <summary>名前の日時（<c>yyyy-MM-dd HH-mm-ss</c>）。</summary>
    FileName,

    /// <summary>v1.x から移した試合で元動画が分からないときの、試合ファイルの日時。</summary>
    ClipFileTime,
}

/// <summary>録画日時とその出所。</summary>
public readonly record struct RecordingDate(DateTime Value, RecordingDateSource Source);

/// <summary>
/// 元動画の録画日時を決める（PRC-16。純粋ロジック）。保存先の年月日と試合日時の基準になる。
/// 「元動画の作成日」を基本とし、コピーで作成日時が新しくなったファイルは名前の日時・更新日時で補う。
/// </summary>
public static partial class RecordingDateResolver
{
    /// <summary>作成日時と更新日時の比較で、同時刻とみなす幅（ファイルシステムの丸め・書き込み遅れ）。</summary>
    public static readonly TimeSpan CopyTolerance = TimeSpan.FromSeconds(2);

    private const string NameTimestampFormat = "yyyy-MM-dd HH-mm-ss";

    // 名前の先頭の日時（OBS 既定の "2026-10-10 17-17-41"）。
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}")]
    private static partial Regex NameTimestamp();

    /// <summary>
    /// 録画日時を決める。作成日時 ≤ 更新日時（＋許容幅）なら作成日時。作成日時の方が新しい（コピーされた）なら、
    /// 名前が日時形式ならその日時、そうでなければ更新日時。秒未満は切り捨てる（試合 DB の精度に合わせる）。
    /// </summary>
    public static RecordingDate Resolve(DateTime creationTime, DateTime lastWriteTime, string fileName)
    {
        if (creationTime <= lastWriteTime + CopyTolerance)
        {
            return new RecordingDate(ToSeconds(creationTime), RecordingDateSource.CreationTime);
        }

        return TryParseNameTimestamp(fileName, out var fromName)
            ? new RecordingDate(fromName, RecordingDateSource.FileName)
            : new RecordingDate(ToSeconds(lastWriteTime), RecordingDateSource.LastWriteTime);
    }

    private static DateTime ToSeconds(DateTime value) =>
        new(value.Ticks - (value.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);

    /// <summary>名前（パス可・拡張子可）の先頭が <c>yyyy-MM-dd HH-mm-ss</c> ならその日時を返す。</summary>
    public static bool TryParseNameTimestamp(string? fileName, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        var m = NameTimestamp().Match(Path.GetFileName(fileName));
        return m.Success
            && DateTime.TryParseExact(m.Value, NameTimestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>試合 DB に保存するトークン。</summary>
    public static string ToToken(RecordingDateSource source) => source switch
    {
        RecordingDateSource.CreationTime => "creation_time",
        RecordingDateSource.LastWriteTime => "last_write_time",
        RecordingDateSource.FileName => "file_name",
        _ => "clip_file_time",
    };

    /// <summary>トークンを出所にする。未知は null。</summary>
    public static RecordingDateSource? FromToken(string? token) => token switch
    {
        "creation_time" => RecordingDateSource.CreationTime,
        "last_write_time" => RecordingDateSource.LastWriteTime,
        "file_name" => RecordingDateSource.FileName,
        "clip_file_time" => RecordingDateSource.ClipFileTime,
        _ => null,
    };
}
