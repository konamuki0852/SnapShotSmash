using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace SmashSnapShot.Wpf.Services;

/// <summary>自動分割での録画 1 本の結果（ENT-14 の Items）。</summary>
/// <param name="FileName">録画のファイル名（パスは持たない）。</param>
/// <param name="Result"><see cref="ScheduleStatusItem.Split"/>・<see cref="ScheduleStatusItem.InUse"/>・<see cref="ScheduleStatusItem.Failed"/>。</param>
/// <param name="Matches">保存した試合の数。</param>
/// <param name="Skipped">同じ名前の試合ファイルがあったので保存しなかった数。</param>
/// <param name="Message">失敗の理由（要約）。</param>
public sealed record ScheduleStatusItem(string FileName, string Result, int Matches = 0, int Skipped = 0, string? Message = null)
{
    /// <summary>分割した。</summary>
    public const string Split = "split";

    /// <summary>録画ソフトが書いている途中なので見送った。</summary>
    public const string InUse = "in_use";

    /// <summary>失敗した。</summary>
    public const string Failed = "failed";
}

/// <summary>前回の自動分割の結果（ENT-14・<c>schedule-status.json</c>）。秘匿情報は含まない。</summary>
public sealed class ScheduleStatus
{
    /// <summary>始めた日時。</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>終えた日時。null のあいだは実行中（または途中で終わった）。</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>何もできなかった・途中で止めた理由（ERR-16 の要約）。</summary>
    public string? Problem { get; set; }

    /// <summary>録画ごとの結果（処理した順）。</summary>
    public List<ScheduleStatusItem> Items { get; set; } = [];
}

/// <summary>
/// 前回の自動分割の結果ファイル（ENT-14）の読み書きと、画面に出す文（SCR-19-I12）。
/// 書き込みは一時ファイルに書いてから置き換える（読む側が書きかけを読まない）。失敗は無視する。
/// </summary>
public static class ScheduleStatusFile
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>既定の場所（<c>%APPDATA%\SmashSnapShot\schedule-status.json</c>）。</summary>
    public static string DefaultPath => Path.Combine(AppPaths.AppDataDir, "schedule-status.json");

    /// <summary>読む。無い・壊れているなら null。</summary>
    public static ScheduleStatus? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<ScheduleStatus>(File.ReadAllText(path, Encoding.UTF8)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>書く（失敗しても例外にしない）。</summary>
    public static void Write(string path, ScheduleStatus status)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(status, Options), new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLog.Warn("Schedule", $"結果ファイルを書けませんでした: {ex.Message}");
        }
    }

    /// <summary>
    /// 前回の結果を画面に出す文にする（SCR-19-I12）。<paramref name="running"/> は自動分割が今動いているか（Mutex の有無）。
    /// </summary>
    public static string Describe(ScheduleStatus? status, bool running)
    {
        if (status is null)
        {
            return running ? "分割しています…" : "まだ分割していません。";
        }

        var started = When(status.StartedAt);
        if (status.FinishedAt is null)
        {
            return running ? $"分割しています…（{started} から。ここまで {Count(status)}）" : $"{started} に始めた分割は途中で終わりました（{Count(status)}）。";
        }

        var finished = When(status.FinishedAt.Value);
        var lines = new List<string>();
        if (status.Problem is { Length: > 0 } problem)
        {
            lines.Add(status.Items.Count == 0 ? $"{finished}: 分割できませんでした。{problem}" : $"{finished}: 途中で止めました（{Count(status)}）。{problem}");
        }
        else if (status.Items.Count == 0)
        {
            lines.Add($"{finished}: 分割する録画はありませんでした。");
        }
        else
        {
            lines.Add($"{finished}: {Count(status)}。");
        }

        lines.AddRange(status.Items
            .Where(i => i.Result == ScheduleStatusItem.Failed)
            .Select(i => $"・{i.FileName}: {i.Message ?? "失敗しました"}"));
        return string.Join(Environment.NewLine, lines);
    }

    private static string Count(ScheduleStatus status)
    {
        var split = status.Items.Where(i => i.Result == ScheduleStatusItem.Split).ToList();
        var parts = new List<string> { $"録画 {split.Count} 本を分割し {split.Sum(i => i.Matches)} 試合を保存" };
        var skipped = status.Items.Sum(i => i.Skipped);
        if (skipped > 0)
        {
            parts.Add($"保存済みの {skipped} 試合は飛ばしました");
        }

        var inUse = status.Items.Count(i => i.Result == ScheduleStatusItem.InUse);
        if (inUse > 0)
        {
            parts.Add($"録画中の {inUse} 本は次回に回しました");
        }

        var failed = status.Items.Count(i => i.Result == ScheduleStatusItem.Failed);
        if (failed > 0)
        {
            parts.Add($"{failed} 本は失敗しました");
        }

        return string.Join("、", parts);
    }

    private static string When(DateTime time) => time.ToString("M/d H:mm", CultureInfo.InvariantCulture);
}
