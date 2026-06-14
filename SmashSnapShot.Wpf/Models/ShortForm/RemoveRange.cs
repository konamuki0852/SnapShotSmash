using CommunityToolkit.Mvvm.ComponentModel;

namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>中間カットで除去する1区間（秒）</summary>
public partial class RemoveRange : ObservableObject
{
    public RemoveRange(double start, double end)
    {
        this.start = start;
        this.end = end;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private double start;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private double end;

    public string Label => $"{Fmt(Start)} 〜 {Fmt(End)} を除去";

    private static string Fmt(double sec)
    {
        var m = (int)(sec / 60);
        var s = sec % 60;
        return $"{m}:{s:00.0}";
    }
}
