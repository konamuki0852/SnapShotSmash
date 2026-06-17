using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Wpf.ViewModels;

// タイトル行・コメント行（いずれも複数行。行ごとに色/フォント/サイズ/縁取り、帯色は共通）。
public partial class ShortFormEditorViewModel
{
    // ===== タイトル（複数行。行ごとに色/フォント/サイズ/縁取りを指定可。帯色は共通） =====
    public ObservableCollection<TextLine> TitleLines { get; } = new();
    [ObservableProperty] private string titleBandColor = "000000";

    [RelayCommand]
    private void AddTitleLine() => TitleLines.Add(new TextLine { Text = "" });

    [RelayCommand]
    private void RemoveTitleLine(TextLine line)
    {
        if (TitleLines.Count > 1) TitleLines.Remove(line);
    }

    // ===== コメント（複数行。タイトルと同様。帯色・表示有無は共通） =====
    [ObservableProperty] private bool commentEnabled;
    [ObservableProperty] private string commentBandColor = "000000";
    public ObservableCollection<TextLine> CommentLines { get; } = new();

    [RelayCommand]
    private void AddCommentLine() => CommentLines.Add(new TextLine { Text = "", FontSize = 44 });

    [RelayCommand]
    private void RemoveCommentLine(TextLine line)
    {
        if (CommentLines.Count > 1) CommentLines.Remove(line);
    }
}
