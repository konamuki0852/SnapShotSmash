using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Data;

/// <summary>試合 DB の値の変換（日時・列挙のトークン・NULL）と、検索語の組み立て。</summary>
internal static partial class DbValues
{
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss";

    // 日付の検索語（"10/10" や "2026/10/10"）。
    [GeneratedRegex(@"^(?:(?<y>\d{4})/)?(?<m>\d{1,2})/(?<d>\d{1,2})$")]
    private static partial Regex DateSearch();

    public static string Time(DateTime value) => value.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static DateTime ParseTime(string text) =>
        DateTime.ParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None);

    public static object Value(object? value) => value ?? DBNull.Value;

    public static object TimeOrNull(DateTime? value) => value is DateTime v ? Time(v) : DBNull.Value;

    public static string? SourceToken(InfoSource? source) => source switch
    {
        InfoSource.Auto => "auto",
        InfoSource.Manual => "manual",
        InfoSource.FileName => "file_name",
        _ => null,
    };

    public static InfoSource? ParseSource(string? token) => token switch
    {
        "auto" => InfoSource.Auto,
        "manual" => InfoSource.Manual,
        "file_name" => InfoSource.FileName,
        _ => null,
    };

    public static string? OutcomeToken(MatchOutcome? outcome) => outcome is MatchOutcome o ? WinLoseParsing.ToToken(o) : null;

    public static void Add(SqliteCommand command, string name, object? value) =>
        command.Parameters.AddWithValue(name, Value(value));

    /// <summary>LIKE の部分一致パターン（%・_・\ はエスケープ。ESCAPE '\' と組で使う）。空なら null。</summary>
    public static string? ContainsPattern(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return null;
        }

        var escaped = search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        return "%" + escaped + "%";
    }

    /// <summary>日付の検索語を試合日時（ISO 8601）の LIKE パターンにする。日付でなければ null。</summary>
    public static string? DatePattern(string? search)
    {
        var m = DateSearch().Match(search?.Trim() ?? "");
        if (!m.Success)
        {
            return null;
        }

        var month = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        var day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
        if (month is < 1 or > 12 || day is < 1 or > 31)
        {
            return null;
        }

        var year = m.Groups["y"].Success ? m.Groups["y"].Value : "____";
        return $"{year}-{month:00}-{day:00}T%";
    }

    public static double? NullableDouble(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);

    public static long? NullableLong(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    public static string? NullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static DateTime? NullableTime(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : ParseTime(reader.GetString(ordinal));
}
