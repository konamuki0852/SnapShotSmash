namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 試合の保存先（保存ルート）が使えないことを表す（ERR-13）。未設定・存在しない・書き込めないのいずれか。
/// </summary>
public sealed class SaveRootUnavailableException(string? saveRoot, string reason, Exception? inner = null)
    : Exception($"試合の保存先に書き込めません（{saveRoot ?? "未設定"}）: {reason}", inner)
{
    /// <summary>保存ルート（未設定なら null）。</summary>
    public string? SaveRoot { get; } = saveRoot;
}

/// <summary>保存先に同じ名前のファイルがあることを表す（ERR-14。保存の前に利用者へ方針を尋ねる）。</summary>
public sealed class FileNameConflictException(IReadOnlyList<string> paths)
    : Exception($"保存先に同じ名前のファイルが {paths.Count} 件あります。")
{
    /// <summary>同名のファイルがあるパス。</summary>
    public IReadOnlyList<string> Paths { get; } = paths;
}

/// <summary>試合ファイルの名前を変えられなかったことを表す（ERR-11。試合情報は変えていない）。</summary>
public sealed class MatchFileRenameException(string from, string to, Exception inner)
    : Exception($"ファイル名を変更できませんでした: {from} → {to}（{inner.Message}）", inner)
{
    public string From { get; } = from;

    public string To { get; } = to;
}
