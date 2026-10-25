using System.IO;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 試合情報を更新する（PRC-17 の 4。手修正・再判定）。ファイル名の世界戦闘力・勝敗の部分を置き換える必要があれば、
/// 先にファイルを改名してから DB を更新し、DB の更新に失敗したら改名を戻す（ファイルと DB の片方だけ変わらないように）。
/// </summary>
public sealed class MatchInfoUpdater(MatchRepository matches)
{
    /// <summary>試合情報を更新し、更新後の試合を返す。改名できなければ <see cref="MatchFileRenameException"/>（何も変えない）。</summary>
    public MatchRecord Update(MatchRecord match, MatchInfo info, DateTime now)
    {
        var oldPath = match.ClipPath;
        var newPath = NameTokenRules.Apply(oldPath, info.Gsp, info.Outcome);
        var rename = !string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase);
        if (rename)
        {
            Rename(oldPath, newPath);
        }

        try
        {
            matches.UpdateInfo(match.Id, newPath, info, now);
        }
        catch
        {
            if (rename)
            {
                TryRenameBack(newPath, oldPath);
            }

            throw;
        }

        if (rename)
        {
            matches.UpdateThumbPath(match.Id, MoveThumbnail(oldPath, newPath) ?? match.ThumbPath);
        }

        return matches.Get(match.Id)!;
    }

    private static void Rename(string from, string to)
    {
        if (File.Exists(to))
        {
            throw new MatchFileRenameException(from, to, new IOException("同じ名前のファイルがあります。"));
        }

        try
        {
            File.Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MatchFileRenameException(from, to, ex);
        }
    }

    private static void TryRenameBack(string current, string original)
    {
        try
        {
            File.Move(current, original);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("MatchInfo.RenameBack", ex);
        }
    }

    // 永続サムネはパス由来の名前なので旧→新へ移す。移せなければ null（一覧表示時に作り直す）。
    private static string? MoveThumbnail(string oldPath, string newPath)
    {
        try
        {
            var oldThumb = ManagedThumbnailPaths.For(oldPath);
            var newThumb = ManagedThumbnailPaths.For(newPath);
            if (!File.Exists(oldThumb))
            {
                return null;
            }

            File.Move(oldThumb, newThumb, overwrite: true);
            return newThumb;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
