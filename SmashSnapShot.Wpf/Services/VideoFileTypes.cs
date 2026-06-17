namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 入力として受け付ける動画ファイルの拡張子許可リスト（セキュリティ上の入口フィルタ）。
/// ファイルダイアログとドラッグ&amp;ドロップの双方で同じ判定を使う。
/// </summary>
public static class VideoFileTypes
{
    /// <summary>許可する拡張子（先頭ドット付き・大文字小文字を無視）。</summary>
    public static readonly IReadOnlySet<string> Extensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mov", ".mkv", ".ts", ".m2ts", ".avi", ".webm" };

    /// <summary>パスの拡張子が許可リストに含まれるか。</summary>
    public static bool IsAllowed(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path));
}
