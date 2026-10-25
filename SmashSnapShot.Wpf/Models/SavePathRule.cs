using System.Globalization;
using System.IO;

namespace SmashSnapShot.Wpf.Models;

/// <summary>保存する動画の種別（保存ルート直下のフォルダが分かれる）。</summary>
public enum SaveKind
{
    /// <summary>試合ファイル（カット）。</summary>
    Cut,

    /// <summary>ショート動画。</summary>
    Short,
}

/// <summary>
/// 保存ルート配下の出力先を決める（PRC-16・REQ-21。純粋ロジック）。
/// カット＝<c>{保存ルート}\カット\{yyyy}\{MM}\{dd}</c>、ショート＝<c>{保存ルート}\ショート\{yyyy}\{MM}\{dd}</c>。
/// 年月日は録画日時のローカル日付（日付をまたいだ録画も録画開始の日に入れる）。
/// </summary>
public static class SavePathRule
{
    /// <summary>カット（試合ファイル）のフォルダ名。</summary>
    public const string CutFolderName = "カット";

    /// <summary>ショートのフォルダ名。</summary>
    public const string ShortFolderName = "ショート";

    /// <summary>種別と録画日時から出力フォルダを決める（作成はしない）。</summary>
    public static string FolderFor(string saveRoot, SaveKind kind, DateTime recordedAt)
    {
        var kindFolder = kind == SaveKind.Cut ? CutFolderName : ShortFolderName;
        return Path.Combine(
            saveRoot,
            kindFolder,
            recordedAt.ToString("yyyy", CultureInfo.InvariantCulture),
            recordedAt.ToString("MM", CultureInfo.InvariantCulture),
            recordedAt.ToString("dd", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 出力フォルダとファイル名を結合する。ファイル名のディレクトリ成分は捨て、結果が保存ルートの外になる場合は例外にする
    /// （名前に <c>..</c> や区切りが混ざっても保存ルート外へ書き出さない）。
    /// </summary>
    public static string CombineInside(string saveRoot, string folder, string fileName)
    {
        var name = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            throw new ArgumentException($"ファイル名が正しくありません: {fileName}", nameof(fileName));
        }

        var full = Path.GetFullPath(Path.Combine(folder, name));
        if (!IsInside(saveRoot, full))
        {
            throw new ArgumentException($"保存ルートの外には保存できません: {full}", nameof(folder));
        }

        return full;
    }

    /// <summary>同名のファイルがあれば「名前 (2).拡張子」「名前 (3).拡張子」…と空いている名前にする（ショートの書き出し用）。</summary>
    public static string Unique(string path, Func<string, bool> exists)
    {
        if (!exists(path))
        {
            return path;
        }

        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var n = 2; ; n++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>パスが保存ルートの配下（ルート自身は含まない）かどうか。大文字小文字は区別しない。</summary>
    public static bool IsInside(string saveRoot, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(saveRoot)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
