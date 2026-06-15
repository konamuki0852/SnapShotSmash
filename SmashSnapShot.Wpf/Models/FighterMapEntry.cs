using CommunityToolkit.Mvvm.ComponentModel;

namespace SmashSnapShot.Wpf.Models;

/// <summary>キャラ名マップ編集用の1行（認識文字→日本語名）。</summary>
public partial class FighterMapEntry : ObservableObject
{
    [ObservableProperty] private string key = "";
    [ObservableProperty] private string japanese = "";

    public FighterMapEntry() { }

    public FighterMapEntry(string key, string japanese)
    {
        Key = key;
        Japanese = japanese;
    }
}
