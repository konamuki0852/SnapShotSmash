using System.Collections.ObjectModel;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>タイムライン上の 1 シーン（サムネブロック）。位置・幅は元動画内の時刻に比例する。</summary>
public record TimelineBlock(SceneViewModel Scene, double LeftPx, double WidthPx);

/// <summary>タイムラインの目盛り（1 分ごと）。</summary>
public record TimelineTick(double LeftPx, string Label);

/// <summary>
/// シーン一覧を「時系列タイムライン」で見せる画面（SCR-12）の ViewModel。
/// 各シーンを元動画内の時刻に比例した位置・幅で 1 行に並べ、その下に時刻目盛りを出す。
/// これにより各分割が動画全体のどのあたりにあるかが一目で分かる。複数ファイル選択時は各ファイルを連結して並べる。
/// </summary>
public class SceneTimelineViewModel
{
    /// <summary>1 秒あたりのピクセル数（横方向の縮尺）。横に長くなる分はスクロールで見る。</summary>
    public const double PixelsPerSecond = 8.0;

    /// <summary>タイムライン全体の幅（px）。右端に少し余白を足す。</summary>
    public double TotalWidthPx { get; }

    /// <summary>サムネブロック（選択状態は元の <see cref="SceneViewModel"/> と共有）。</summary>
    public ObservableCollection<TimelineBlock> Blocks { get; } = [];

    /// <summary>時刻目盛り（1 分ごと）。</summary>
    public ObservableCollection<TimelineTick> Ticks { get; } = [];

    public SceneTimelineViewModel(IEnumerable<SceneViewModel> scenes)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        // 複数ファイルは前のファイルの長さぶんオフセットして連結（単一ファイルならオフセット 0）。
        double fileOffset = 0, currentFileMaxEnd = 0;
        string? currentFile = null;

        foreach (var s in scenes)
        {
            if (!string.Equals(s.Info.InputPath, currentFile, StringComparison.Ordinal))
            {
                if (currentFile is not null)
                {
                    fileOffset += currentFileMaxEnd;
                }
                currentFile = s.Info.InputPath;
                currentFileMaxEnd = 0;
            }

            var globalStart = fileOffset + s.Info.StartSec;
            Blocks.Add(new TimelineBlock(s, globalStart * PixelsPerSecond, Math.Max(s.Info.DurationSec * PixelsPerSecond, 3)));
            currentFileMaxEnd = Math.Max(currentFileMaxEnd, s.Info.EndSec);
        }

        var totalSec = fileOffset + currentFileMaxEnd;
        TotalWidthPx = totalSec * PixelsPerSecond + 40;

        for (var t = 0.0; t <= totalSec + 0.5; t += 60)
        {
            var m = (int)t / 60;
            var sec = (int)t % 60;
            Ticks.Add(new TimelineTick(t * PixelsPerSecond, $"{m}:{sec:D2}"));
        }
    }
}
