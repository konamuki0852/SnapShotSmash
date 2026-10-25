namespace SmashSnapShot.Wpf.Models;

/// <summary>作成動画ファイルの種別（カット保存 / ショート書き出し）。</summary>
public static class ManagedFileKinds
{
    public const string Cut = "cut";
    public const string Short = "short";
}

/// <summary>
/// 作成動画ファイルの登録情報（ENT-06）。settings.json に永続化し、ファイル管理画面（SCR-08）で一覧する。
/// アップロード状態（<see cref="Uploaded"/>）は種別が <see cref="ManagedFileKinds.Short"/> のときのみ意味を持つ。
/// </summary>
public sealed class ManagedFileEntry
{
    /// <summary>作成ファイルの絶対パス（一意キー）。</summary>
    public string Path { get; set; } = "";

    /// <summary>種別（<see cref="ManagedFileKinds"/> の値）。</summary>
    public string Kind { get; set; } = ManagedFileKinds.Cut;

    /// <summary>アップロード済みか（ショートのみ意味を持つ）。</summary>
    public bool Uploaded { get; set; }

    /// <summary>この動画からショートを作成したか（カットのみ意味を持つ。ショート書き出し時に自動で立つ）。</summary>
    public bool Shorted { get; set; }

    /// <summary>抽出済みの世界戦闘力（カットのみ意味を持つ。GSP 抽出（FN-21）成功時に設定。未抽出は null）。</summary>
    public long? Gsp { get; set; }

    /// <summary>
    /// 1P の勝敗（カットのみ意味を持つ。勝敗判定（FN-22）で設定。`win`／`lose`／`unknown`（判定不可）。未判定は null）。
    /// トークンは <see cref="WinLoseParsing"/> の定数に対応する。
    /// </summary>
    public string? WinLose { get; set; }
}
