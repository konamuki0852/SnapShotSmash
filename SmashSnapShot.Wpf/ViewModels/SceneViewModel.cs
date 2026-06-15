using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>レビュー画面のシーンカード1枚分</summary>
public partial class SceneViewModel : ObservableObject
{
    public SceneViewModel(int index, SceneInfo info, bool preselected)
    {
        Index = index;
        Info = info;
        isSelected = preselected;
    }

    public int Index { get; }
    public SceneInfo Info { get; }

    public string Title => $"シーン {Index + 1}";
    public string SourceName => Info.SourceName;

    public string DurationText
    {
        get
        {
            var sec = (int)Info.DurationSec;
            return $"{sec / 60}分{sec % 60:D2}秒";
        }
    }

    [ObservableProperty]
    private bool isSelected;

    /// <summary>選択数の再計算用（MainViewModelが購読）</summary>
    public event Action? SelectionChanged;

    partial void OnIsSelectedChanged(bool value) => SelectionChanged?.Invoke();
}
