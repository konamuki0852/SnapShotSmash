using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// ショート編集の永続化パラメータ（時間トリミングを除く）。
/// 次の動画やアプリ再起動後も同じ設定で始められるよう AppSettings に保存する。
/// TrimStart/TrimEnd/RemoveRanges（時間トリミング）は動画ごとに異なるため保存しない。
/// </summary>
public class ShortFormSettings
{
    public bool HasData { get; set; }

    public ShortFormPreset Preset { get; set; } = ShortFormPreset.YouTubeShorts;

    public double StatusBarH { get; set; }
    public double TopControlsH { get; set; }
    public double TitleH { get; set; }
    public double BottomControlsH { get; set; }

    public string TitleBandColor { get; set; } = "000000";
    public string CommentBandColor { get; set; } = "000000";
    public bool CommentEnabled { get; set; }
    public bool MatchupEnabled { get; set; } = true;

    public int Fps { get; set; } = 30;
    public bool UseGpu { get; set; } = true;

    public List<TextLine> TitleLines { get; set; } = new();
    public List<TextLine> CommentLines { get; set; } = new();

    // BGM（ファイル・音量・フェード等。動画の時間トリミングとは別物なので保存する）
    public string? BgmPath { get; set; }
    public double BgmInSec { get; set; }
    public double BgmOutSec { get; set; }
    public double BgmVolume { get; set; } = 0.6;
    public double OrigVolume { get; set; } = 1.0;
    public double BgmFadeIn { get; set; }
    public double BgmFadeOut { get; set; } = 1.0;
    public bool BgmLoop { get; set; }
}
