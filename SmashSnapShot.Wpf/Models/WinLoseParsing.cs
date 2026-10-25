using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 勝敗（<see cref="MatchOutcome"/>）の永続トークン・ファイル名サフィックス（`_W`/`_L`）・表示文字列の相互変換（純粋ロジック）。
/// ファイル名では勝敗を**末尾**に置く（GSP サフィックスより後）。判定不可はファイル名に付けない。
/// </summary>
public static partial class WinLoseParsing
{
    /// <summary>ENT-06 `WinLose` の永続トークン。</summary>
    public const string WinToken = "win";
    public const string LoseToken = "lose";
    public const string UnknownToken = "unknown";

    // ファイル名末尾の勝敗サフィックス `_W` / `_L`（再付与時に置換する）。
    [GeneratedRegex(@"_([WL])$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNameSuffix();

    /// <summary>勝敗を永続トークン（win/lose/unknown）にする。</summary>
    public static string ToToken(MatchOutcome outcome) => outcome switch
    {
        MatchOutcome.Win => WinToken,
        MatchOutcome.Lose => LoseToken,
        _ => UnknownToken,
    };

    /// <summary>永続トークンを勝敗にする。未知・null は null。</summary>
    public static MatchOutcome? FromToken(string? token) => token switch
    {
        WinToken => MatchOutcome.Win,
        LoseToken => MatchOutcome.Lose,
        UnknownToken => MatchOutcome.Unknown,
        _ => null,
    };

    /// <summary>ファイル名サフィックス（勝ち=`_W`／負け=`_L`／判定不可=なし）。</summary>
    public static string FileSuffix(MatchOutcome outcome) => outcome switch
    {
        MatchOutcome.Win => "_W",
        MatchOutcome.Lose => "_L",
        _ => "",
    };

    /// <summary>一覧表示用の文字列（勝ち／負け／判定不可。未判定・未知は空）。</summary>
    public static string DisplayText(string? token) => FromToken(token) switch
    {
        MatchOutcome.Win => "勝ち",
        MatchOutcome.Lose => "負け",
        MatchOutcome.Unknown => "判定不可",
        _ => "",
    };

    /// <summary>
    /// ファイル名の拡張子直前（末尾）に勝敗サフィックス（`_W`/`_L`）を付与した新パスを返す。既存の `_W`/`_L` は置換する。
    /// 判定不可は付与せず、既存サフィックスの除去のみ行う。
    /// </summary>
    public static string ApplyToFileName(string path, MatchOutcome outcome)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = FileNameSuffix().Replace(Path.GetFileNameWithoutExtension(path), "");
        var ext = Path.GetExtension(path);
        return Path.Combine(dir, $"{stem}{FileSuffix(outcome)}{ext}");
    }

    /// <summary>ファイル名末尾の `_W`/`_L` から勝敗を取り出す（判定不可は末尾に付かないため対象外）。</summary>
    public static bool TryParseFromFileName(string? path, out MatchOutcome outcome)
    {
        outcome = MatchOutcome.Unknown;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var m = FileNameSuffix().Match(Path.GetFileNameWithoutExtension(path));
        if (!m.Success)
        {
            return false;
        }

        outcome = string.Equals(m.Groups[1].Value, "W", System.StringComparison.OrdinalIgnoreCase)
            ? MatchOutcome.Win : MatchOutcome.Lose;
        return true;
    }
}
