namespace SmashSnapShot.Wpf.Models;

/// <summary>
/// 検出された1シーン（区間）の情報。**カット前**の段階で、元動画の区間 [StartSec, EndSec] と
/// レビュー用サムネイルを持つ。実際のカットは、選択後（保存時）にこの区間情報から行う。
/// </summary>
/// <param name="SourceName">表示・出力名に使う元ファイル名（拡張子なし・無害化済み）。</param>
/// <param name="InputPath">元動画のフルパス（保存時のカット元）。</param>
/// <param name="StartSec">区間の開始秒。</param>
/// <param name="EndSec">区間の終了秒。</param>
/// <param name="ThumbPath">レビュー用サムネイル（元動画の区間先頭付近のフレーム）。生成失敗時は空文字。</param>
public record SceneInfo(string SourceName, string InputPath, double StartSec, double EndSec, string ThumbPath)
{
    public double DurationSec => EndSec - StartSec;
}
