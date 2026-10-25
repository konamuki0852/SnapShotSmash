using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 初回ガイドで出す保存ルートの候補を、v1.x の保存先から推定する（PRC-21。純粋ロジック）。
/// v1.x の試合ファイルのフォルダに共通する親を取り、末尾が日付らしいフォルダ（"10"・"9_13" 等）なら上へたどる。
/// </summary>
public static partial class SaveRootSuggestion
{
    // 月・日・"月_日" のような日付らしいフォルダ名。
    [GeneratedRegex(@"^\d{1,4}(?:[_\-]\d{1,2})*$")]
    private static partial Regex DateLikeFolder();

    /// <summary>候補のフォルダ。決められなければ null（ドライブ直下は候補にしない）。</summary>
    public static string? Suggest(IEnumerable<string> cutFilePaths, string? lastSaveFolder)
    {
        var folders = cutFilePaths
            .Select(Path.GetDirectoryName)
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => d!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders.Count == 0 && !string.IsNullOrWhiteSpace(lastSaveFolder))
        {
            folders.Add(lastSaveFolder);
        }

        if (folders.Count == 0)
        {
            return null;
        }

        var common = folders.Skip(1).Aggregate(folders[0], CommonParent);
        while (!string.IsNullOrEmpty(common) && DateLikeFolder().IsMatch(Path.GetFileName(Path.TrimEndingDirectorySeparator(common))))
        {
            common = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(common)) ?? "";
        }

        var isDriveRoot = string.IsNullOrEmpty(common) || Path.GetPathRoot(common) == common || Path.GetDirectoryName(common) is null;
        return isDriveRoot ? null : Path.TrimEndingDirectorySeparator(common);
    }

    private static string CommonParent(string a, string b)
    {
        var pa = Path.TrimEndingDirectorySeparator(a).Split(Path.DirectorySeparatorChar);
        var pb = Path.TrimEndingDirectorySeparator(b).Split(Path.DirectorySeparatorChar);
        var n = 0;
        while (n < pa.Length && n < pb.Length && string.Equals(pa[n], pb[n], StringComparison.OrdinalIgnoreCase))
        {
            n++;
        }

        return n == 0 ? "" : string.Join(Path.DirectorySeparatorChar, pa.Take(n)) + (n == 1 ? Path.DirectorySeparatorChar : "");
    }
}
