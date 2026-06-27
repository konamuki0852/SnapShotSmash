namespace SmashSnapShot.Wpf.Models;

/// <summary>ファイルサイズ（バイト）を人間可読な文字列にする純粋関数。表示用（比較は実バイトで行う）。</summary>
public static class FileSizeFormat
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    /// <summary>バイト数を "1.2 MB" のような文字列にする。負値は空文字。</summary>
    public static string Humanize(long bytes)
    {
        if (bytes < 0)
        {
            return "";
        }

        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < Units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} {Units[unit]}" : $"{size:0.#} {Units[unit]}";
    }
}
