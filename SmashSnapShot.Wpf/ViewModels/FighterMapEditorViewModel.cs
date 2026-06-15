using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>キャラ名マップ（認識文字→日本語名）の編集ViewModel。</summary>
public partial class FighterMapEditorViewModel : ObservableObject
{
    public ObservableCollection<FighterMapEntry> Entries { get; } = new();

    /// <summary>絞り込み付き表示ビュー</summary>
    public ICollectionView EntriesView { get; }

    [ObservableProperty] private string filter = "";

    partial void OnFilterChanged(string value) => EntriesView.Refresh();

    public FighterMapEditorViewModel()
    {
        foreach (var kv in FighterNames.GetEffectiveEntries())
            Entries.Add(new FighterMapEntry(kv.Key, kv.Value));

        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = Predicate;
    }

    private bool Predicate(object o)
    {
        if (string.IsNullOrWhiteSpace(Filter)) return true;
        var e = (FighterMapEntry)o;
        var f = Filter.Trim();
        return (e.Key?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false)
            || (e.Japanese?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    [RelayCommand]
    private void Add()
    {
        Filter = ""; // 追加行が隠れないように絞り込みを解除
        Entries.Insert(0, new FighterMapEntry("", ""));
    }

    [RelayCommand]
    private void Remove(FighterMapEntry entry) => Entries.Remove(entry);

    /// <summary>編集内容を保存し、実効マップへ反映する。</summary>
    public void Persist() =>
        FighterNames.SaveEdited(
            Entries.Select(e => new KeyValuePair<string, string>(e.Key, e.Japanese)));
}
