namespace SmashSnapShot.Wpf.Models;

/// <summary>カット済みシーン1つ分の情報（SourceNameは元ファイル名）</summary>
public record SceneInfo(string FilePath, string ThumbPath, double DurationSec, string SourceName);
