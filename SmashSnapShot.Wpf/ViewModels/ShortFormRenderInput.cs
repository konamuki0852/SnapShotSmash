using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// ショート書き出しジョブ（<see cref="Jobs.RenderShortJob"/>）に渡す、編集内容のスナップショット。
/// スタジオを閉じても書き出せるよう、レンダリング要求と、完了時に消す一時ファイルの所有権を持つ。
/// </summary>
/// <param name="Request">レンダリング要求（入力動画・オーバーレイ PNG・残す区間・出力先・対戦カード等）。</param>
/// <param name="ThumbnailTime">出力動画のカバー画像に使う、本動画の時刻（秒）。</param>
/// <param name="OwnedTempFiles">完了時に消す一時ファイル（オーバーレイ PNG・対戦カードのコピー）。</param>
public sealed record ShortFormRenderInput(ShortFormRenderRequest Request, double ThumbnailTime, IReadOnlyList<string> OwnedTempFiles);
