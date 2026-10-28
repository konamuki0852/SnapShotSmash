namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>準備（FFmpeg）の案内の文言と行き先。初回ガイド・取り込みの案内帯・設定で同じものを使う。</summary>
public static class SetupTexts
{
    /// <summary>FFmpeg の入手ページ。</summary>
    public const string FFmpegDownloadUrl = "https://ffmpeg.org/download.html";

    /// <summary>FFmpeg の入れ方（専門用語を使わず、置き場所は「アプリのフォルダを開く」で示す）。</summary>
    public const string FFmpegInstallHint =
        "入手ページで Windows 用の圧縮ファイル（zip など）を落として展開し、中の bin フォルダにある ffmpeg.exe と ffprobe.exe を、"
        + "「アプリのフォルダを開く」で開くフォルダに置いてから「もう一度確認」を押してください。";

    /// <summary>ffmpeg.exe を置くフォルダ（アプリの実行ファイルのあるフォルダ）。</summary>
    public static string AppFolder => AppContext.BaseDirectory;

    /// <summary>確かめても見つからなかったことと、その時刻（確かめたことが分かるように）。まだ確かめていなければ null。</summary>
    public static string? FFmpegNotFound(DateTime? checkedAt) =>
        checkedAt is { } at ? $"見つかりませんでした（{at:H:mm:ss} に確認）。置いた場所とファイル名を確かめてください。" : null;
}
