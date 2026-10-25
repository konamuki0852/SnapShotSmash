using System.Globalization;
using System.IO;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 試合ファイル（カット）の名前を、設定のファイル名規則（部品を <c>_</c> で並べたもの）から組み立てる（PRC-05。純粋ロジック）。
/// 値が無い部品（世界戦闘力なし・勝敗が勝ち/負け以外）は、その部品と区切りごと省く。
/// </summary>
public static class FileNameBuilder
{
    /// <summary>録画名（拡張子なしの元名）の部品。</summary>
    public const string RecordingToken = "{録画名}";

    /// <summary>録画内の番号（3 桁ゼロ埋め）の部品。</summary>
    public const string NumberToken = "{番号}";

    /// <summary>世界戦闘力（数字のみ）の部品。</summary>
    public const string GspToken = "{世界戦闘力}";

    /// <summary>勝敗（W/L）の部品。</summary>
    public const string OutcomeToken = "{勝敗}";

    /// <summary>既定のファイル名規則（v1.x の命名と同じ並び）。</summary>
    public const string DefaultPattern = "{録画名}_{番号}_{世界戦闘力}_{勝敗}";

    /// <summary>録画名の部品の最大文字数（v1.x と同じ）。</summary>
    public const int MaxRecordingNameLength = 60;

    /// <summary>規則が使えるか（録画名と番号は必須。無いと同じ録画の試合が同名になる）。</summary>
    public static bool IsValidPattern(string? pattern) =>
        !string.IsNullOrWhiteSpace(pattern)
        && pattern.Contains(RecordingToken, StringComparison.Ordinal)
        && pattern.Contains(NumberToken, StringComparison.Ordinal);

    /// <summary>規則と試合の値からファイル名（拡張子つき）を作る。規則が使えなければ既定の規則を使う。</summary>
    public static string Build(string? pattern, string recordingName, int matchNo, long? gsp, MatchOutcome? outcome,
        string extension = ".mp4")
    {
        var parts = (IsValidPattern(pattern) ? pattern! : DefaultPattern).Split('_');
        var values = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var value = part switch
            {
                RecordingToken => SanitizeRecordingName(recordingName),
                NumberToken => matchNo.ToString("D3", CultureInfo.InvariantCulture),
                GspToken => gsp is long g ? g.ToString(CultureInfo.InvariantCulture) : "",
                OutcomeToken => outcome switch
                {
                    MatchOutcome.Win => "W",
                    MatchOutcome.Lose => "L",
                    _ => "",
                },
                _ => RemoveInvalidChars(part),
            };

            if (value.Length > 0)
            {
                values.Add(value);
            }
        }

        return string.Join("_", values) + extension;
    }

    /// <summary>録画名の部品を無害化する（禁止文字・先頭の記号/空白の除去、60 文字上限、空なら "video"）。</summary>
    public static string SanitizeRecordingName(string? name)
    {
        var cleaned = RemoveInvalidChars(name ?? "").TrimStart('-', '.', ' ').Trim();
        if (cleaned.Length > MaxRecordingNameLength)
        {
            cleaned = cleaned[..MaxRecordingNameLength].TrimEnd();
        }

        return cleaned.Length == 0 ? "video" : cleaned;
    }

    private static string RemoveInvalidChars(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string([.. text.Where(c => !invalid.Contains(c))]);
    }
}
