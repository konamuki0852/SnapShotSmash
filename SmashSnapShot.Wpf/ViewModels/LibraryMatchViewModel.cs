using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>試合ライブラリ（SCR-16-I13）の試合カード 1 枚。</summary>
/// <param name="record">試合。</param>
/// <param name="uploaded">この試合のショートを投稿した。</param>
/// <param name="files">ファイルの有無の記憶（省略時はその場で確かめる）。</param>
public sealed partial class LibraryMatchViewModel(MatchRecord record, bool uploaded, FileExistenceCache? files = null) : ObservableObject
{
    private readonly FileExistenceCache _files = files ?? FileExistenceCache.Synchronous;

    public MatchRecord Record { get; } = record;

    /// <summary>この試合のショートを投稿した。</summary>
    public bool IsUploaded { get; } = uploaded;

    public bool HasShort => Record.Shorted;

    [ObservableProperty]
    private bool isSelected;

    /// <summary>お気に入り（SCR-16-I21）。星を押すと替わる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteGlyph), nameof(FavoriteActionText))]
    private bool isFavorite = record.Favorite;

    /// <summary>星（☆＝お気に入りでない／★＝お気に入り）。</summary>
    public string FavoriteGlyph => FavoriteDisplay.Glyph(IsFavorite);

    /// <summary>星を押したときに起きること（読み上げ・ツールチップ）。</summary>
    public string FavoriteActionText => FavoriteDisplay.ActionText(IsFavorite);

    public MatchOutcome? Outcome => Record.Info.Outcome;

    public string OutcomeLabel => Outcome switch
    {
        MatchOutcome.Win => "勝ち",
        MatchOutcome.Lose => "負け",
        MatchOutcome.Unknown => "判定不可",
        _ => "未判定",
    };

    public string NumberText => $"#{Record.MatchNo:000}";

    public string OpponentLabel => Record.Info.OpponentFighter ?? "相手不明";

    public string GspLabel => Record.Info.Gsp is long gsp ? GspParsing.Format(gsp) : "—";

    /// <summary>総合世界戦闘力の表示（無ければ「—」）。</summary>
    public string TotalGspLabel => Record.Info.TotalGsp is long total ? GspParsing.Format(total) : "—";

    /// <summary>「4:22 ・ 19:46」（長さと試合日時の時刻）。</summary>
    public string MetaText => $"{LibraryDisplay.Duration(Record.DurationSec)} ・ {Record.PlayedAt:HH:mm}";

    /// <summary>支援技術に読ませる名前（「#038 マリオ 勝ち」）。</summary>
    public string AutomationName => $"{NumberText} {OpponentLabel} {OutcomeLabel}";

    /// <summary>
    /// 試合ファイルがあるか（表示されたカードだけ調べる。外付けドライブを外したとき等は無い）。
    /// UI スレッドではディスクを読まず、分からないあいだは「あり」（PRC-22 (2)）。結果が出たら <see cref="NotifyFileState"/> で知らされる。
    /// </summary>
    public bool FileExists => _files.ExistsOrAssume(Record.ClipPath);

    public bool IsFileMissing => !FileExists;

    /// <summary>ファイルの有無が分かった・変わった。</summary>
    public void NotifyFileState()
    {
        OnPropertyChanged(nameof(FileExists));
        OnPropertyChanged(nameof(IsFileMissing));
    }
}
