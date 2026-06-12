using System.IO;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>完了画面の保存済みファイル1行分（サムネイル付き）</summary>
public class SavedFileViewModel
{
    public SavedFileViewModel(string filePath, string thumbPath)
    {
        FilePath = filePath;
        ThumbPath = thumbPath;
    }

    public string FilePath { get; }
    public string ThumbPath { get; }
    public string FileName => Path.GetFileName(FilePath);
}
