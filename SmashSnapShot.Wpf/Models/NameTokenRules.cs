using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 保存済みの試合ファイルの名前のうち、世界戦闘力・勝敗の部分だけを書き換える（PRC-17「名前の部分置換」。純粋ロジック）。
/// それ以外の命名は崩さない（v1.x の命名・利用者の規則で作った名前もそのまま保つ）。
/// 並びは「…_{世界戦闘力}_{W|L}」で、勝敗が末尾。
/// </summary>
public static partial class NameTokenRules
{
    // 末尾の勝敗 `_W` / `_L`。
    [GeneratedRegex(@"_[WL]$", RegexOptions.IgnoreCase)]
    private static partial Regex OutcomeSuffix();

    // 勝敗より前の末尾にある世界戦闘力。v1.x の抽出形式 `_GSP{数字}` と、保存時形式 `_{7〜8 桁}` の 2 通り。
    [GeneratedRegex(@"_(?<prefix>GSP)?(?<digits>\d{7,8})$", RegexOptions.IgnoreCase)]
    private static partial Regex GspSuffix();

    /// <summary>勝敗の部分を置き換える（勝ち＝<c>_W</c>／負け＝<c>_L</c>／判定不可・未判定＝取り除く）。</summary>
    public static string ApplyOutcome(string path, MatchOutcome? outcome) =>
        WinLoseParsing.ApplyToFileName(path, outcome ?? MatchOutcome.Unknown);

    /// <summary>
    /// 世界戦闘力の部分を置き換える。既存の値があれば書式（<c>_GSP</c> の有無）を保って数字だけ替え、
    /// 無ければ勝敗の直前（勝敗が無ければ拡張子の直前）に <c>_{数字}</c> を足す。null なら取り除く。
    /// </summary>
    public static string ApplyGsp(string path, long? gsp)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        var outcome = OutcomeSuffix().Match(stem);
        var outcomeSuffix = outcome.Success ? outcome.Value : "";
        if (outcome.Success)
        {
            stem = stem[..outcome.Index];
        }

        var existing = GspSuffix().Match(stem);
        var prefix = existing.Success ? existing.Groups["prefix"].Value : "";
        if (existing.Success)
        {
            stem = stem[..existing.Index];
        }

        var gspPart = gsp is long g ? $"_{prefix}{g.ToString(CultureInfo.InvariantCulture)}" : "";
        return Path.Combine(dir, stem + gspPart + outcomeSuffix + ext);
    }

    /// <summary>世界戦闘力と勝敗の両方を置き換える。</summary>
    public static string Apply(string path, long? gsp, MatchOutcome? outcome) =>
        ApplyOutcome(ApplyGsp(path, gsp), outcome);
}
