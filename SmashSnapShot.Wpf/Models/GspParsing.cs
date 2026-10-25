using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 世界戦闘力（GSP）の読み取り文字列の検証・数値化と、ファイル名への付与（純粋ロジック）。
/// キャラ選択画面の表示は「カンマ区切り 7〜8 桁・ゼロ埋めなし」（例 8,980,527）。
/// これ以外の形は OCR 誤読として棄却する（誤った値をファイル名に付けない）。
/// </summary>
public static partial class GspParsing
{
    // カンマ区切り 7〜8 桁（1〜2 桁 + 3 桁 + 3 桁）。前後に数字・カンマが続く場合は
    // より長い数値（9 桁以上）の一部なので一致させない。
    [GeneratedRegex(@"(?<![\d,])\d{1,2},\d{3},\d{3}(?!,?\d)")]
    private static partial Regex GspPattern();

    // ファイル名に付与済みの GSP サフィックス（再実行時に置換する）
    [GeneratedRegex(@"_GSP\d+", RegexOptions.IgnoreCase)]
    private static partial Regex SuffixPattern();

    // ファイル名末尾の勝敗サフィックス `_W`/`_L`（勝敗判定が付ける。GSP 付与時は保持し GSP の後ろへ回す）
    [GeneratedRegex(@"_[WL]$", RegexOptions.IgnoreCase)]
    private static partial Regex WinLoseSuffix();

    // OCR がカンマの前後に入れる空白（"8, 980, 527" 等）。カンマ前後だけを詰める
    // （全空白を除去すると隣接する別の数字と癒着し、誤読・取りこぼしの原因になる）
    [GeneratedRegex(@"\s*,\s*")]
    private static partial Regex CommaSpacing();

    // ファイル名末尾の GSP。GSP 抽出のリネーム "..._GSP<数値>"（[[ApplyToFileName]] が付与）。末尾に勝敗 `_W`/`_L` が付いても許容する。
    [GeneratedRegex(@"_GSP(\d{6,9})(?:_[WL])?$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNameSuffixGsp();

    // ファイル名末尾の GSP。分割時命名 "..._<連番>_<GSP>"（VideoProcessingService の FileName）。末尾に勝敗 `_W`/`_L` が付いても許容する。
    [GeneratedRegex(@"_\d{3,}_(\d{6,9})(?:_[WL])?$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNameSplitGsp();

    /// <summary>
    /// OCR で読んだ文字列から GSP を取り出す。カンマ前後の空白は詰めて評価し、
    /// パターンに合う数値が「ちょうど 1 種類」のときだけ成功にする（異なる値の混在は曖昧として棄却）。
    /// </summary>
    public static bool TryParse(string? ocrText, out long gsp)
    {
        gsp = 0;
        if (string.IsNullOrWhiteSpace(ocrText))
        {
            return false;
        }

        var text = CommaSpacing().Replace(ocrText, ",");
        long? found = null;
        foreach (Match m in GspPattern().Matches(text))
        {
            var value = long.Parse(m.Value.Replace(",", ""), CultureInfo.InvariantCulture);
            if (found is long f && f != value)
            {
                return false;
            }

            found = value;
        }

        if (found is not long g)
        {
            return false;
        }

        gsp = g;
        return true;
    }

    /// <summary>
    /// ファイル名の拡張子直前に <c>_GSP{数値}</c>（カンマ除去・ゼロ埋めなし）を付与した新パスを返す。
    /// 既存の <c>_GSP数字</c> は置換し、二重付与しない。
    /// </summary>
    public static string ApplyToFileName(string path, long gsp)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        // 末尾に勝敗 `_W`/`_L` があれば一旦外し、GSP を付けてから末尾へ戻す（GSP→勝敗の順を保つ）。
        var wl = WinLoseSuffix().Match(stem);
        var winLose = wl.Success ? wl.Value : "";
        if (wl.Success)
        {
            stem = stem[..wl.Index];
        }

        stem = SuffixPattern().Replace(stem, "");
        return Path.Combine(dir, $"{stem}_GSP{gsp}{winLose}{ext}");
    }

    /// <summary>一覧表示用のカンマ区切り文字列（例 8,980,527）。</summary>
    public static string Format(long gsp) => gsp.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// ファイル名（拡張子除く語幹の末尾）から GSP を取り出す。
    /// 分割時命名 <c>{元名}_{連番}_{GSP}</c> と、GSP 抽出のリネーム <c>{元名}_GSP{GSP}</c> の両方に対応する。
    /// いずれにも一致しなければ false（誤検出を避けるため 6〜9 桁のみ受け付ける）。
    /// </summary>
    public static bool TryParseFromFileName(string? path, out long gsp)
    {
        gsp = 0;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var stem = Path.GetFileNameWithoutExtension(path);
        var m = FileNameSuffixGsp().Match(stem);
        if (!m.Success)
        {
            m = FileNameSplitGsp().Match(stem);
        }

        return m.Success
            && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out gsp);
    }
}
