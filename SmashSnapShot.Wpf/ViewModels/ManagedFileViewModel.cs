using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// ファイル管理画面（SCR-08）の 1 行＝1 ファイル。表示メタ（更新日・サイズ・動画時間・サムネ）と
/// アップロード状態を持つ。メタは生成後にバックグラウンドで埋める（取れた値から順に反映）。
/// </summary>
public partial class ManagedFileViewModel : ObservableObject
{
    /// <summary>アップロード状態が変化したときに呼ばれる（親 VM が永続化に使う）。</summary>
    public Action<ManagedFileViewModel>? UploadedChanged { get; set; }

    public ManagedFileViewModel(ManagedFileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        FilePath = entry.Path;
        FileName = Path.GetFileName(entry.Path);
        Kind = entry.Kind;
        IsShort = entry.Kind == ManagedFileKinds.Short;
        uploaded = entry.Uploaded;
        Shorted = entry.Shorted;
        Gsp = entry.Gsp;
        WinLose = entry.WinLose;
    }

    public string FilePath { get; }
    public string FileName { get; }
    public string Kind { get; }

    /// <summary>ショートか（アップロード済みチェックを活性にする条件）。</summary>
    public bool IsShort { get; }

    /// <summary>この動画からショートを作成済みか（カット動画一覧のマーク用）。</summary>
    public bool Shorted { get; }

    /// <summary>ショート化済みマーク（カット動画一覧の列表示用）。</summary>
    public string ShortedMark => Shorted ? "✓" : "";

    /// <summary>抽出済みの世界戦闘力（カットのみ意味を持つ。未抽出は null）。</summary>
    public long? Gsp { get; }

    /// <summary>GSP の表示文字列（カンマ区切り。未抽出は空）。</summary>
    public string GspText => Gsp is long g ? GspParsing.Format(g) : "";

    /// <summary>勝敗トークン（カットのみ意味を持つ。win/lose/unknown。未判定は null）。</summary>
    public string? WinLose { get; }

    /// <summary>勝敗の表示文字列（勝ち／負け／判定不可。未判定は空）。</summary>
    public string WinLoseText => WinLoseParsing.DisplayText(WinLose);

    /// <summary>種別の表示名。</summary>
    public string KindText => IsShort ? "ショート" : "カット";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastWriteText))]
    private DateTime lastWriteTime;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    private long sizeBytes = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText))]
    private double durationSeconds = -1;

    [ObservableProperty]
    private string? thumbnailPath;

    [ObservableProperty]
    private bool uploaded;

    public string LastWriteText => LastWriteTime == default ? "" : LastWriteTime.ToString("yyyy-MM-dd HH:mm");

    public string SizeText => SizeBytes < 0 ? "" : FileSizeFormat.Humanize(SizeBytes);

    public string DurationText
    {
        get
        {
            if (DurationSeconds < 0)
            {
                return "";
            }

            var t = TimeSpan.FromSeconds(DurationSeconds);
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }
    }

    partial void OnUploadedChanged(bool value) => UploadedChanged?.Invoke(this);
}
