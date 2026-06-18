using CommunityToolkit.Mvvm.ComponentModel;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>キュー上の1件のショート書き出しジョブの状態。</summary>
public enum RenderJobStatus { Queued, Running, Done, Failed, Canceled }

/// <summary>
/// ショート書き出しの1ジョブ。エディタの寿命から独立して描画できるよう、必要な入力
/// （レンダリング要求・サムネ位置）と、完了時に削除する一時ファイルの所有権を持つ。
/// 実行はキュー（<see cref="ShortFormRenderQueue"/>）が逐次行う。
/// </summary>
public partial class ShortFormRenderJob : ObservableObject
{
    /// <summary>レンダリング要求（入力動画・オーバーレイPNG・残す区間・出力先・対戦カード等）。</summary>
    public ShortFormRenderRequest Request { get; }

    /// <summary>出力動画のカバー画像に使う、本動画の時刻（秒）。</summary>
    public double ThumbnailTime { get; }

    /// <summary>一覧表示用の名前（出力ファイル名）。</summary>
    public string DisplayName { get; }

    /// <summary>このジョブが所有し、完了時に削除する一時ファイル（オーバーレイPNG・対戦カードのコピー）。</summary>
    public IReadOnlyList<string> OwnedTempFiles { get; }

    /// <summary>キャンセル用トークンソース。</summary>
    public CancellationTokenSource Cts { get; } = new();

    public ShortFormRenderJob(ShortFormRenderRequest request, double thumbnailTime,
                              string displayName, IReadOnlyList<string> ownedTempFiles)
    {
        Request = request;
        ThumbnailTime = thumbnailTime;
        DisplayName = displayName;
        OwnedTempFiles = ownedTempFiles;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CanOpenFolder))]
    private RenderJobStatus status = RenderJobStatus.Queued;

    [ObservableProperty] private int progress;
    [ObservableProperty] private string statusText = "待機中";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenFolder))]
    private string? resultPath;

    /// <summary>実行中（プログレスバー表示用）。</summary>
    public bool IsRunning => Status == RenderJobStatus.Running;

    /// <summary>キャンセル可能（待機中または実行中）。</summary>
    public bool CanCancel => Status is RenderJobStatus.Queued or RenderJobStatus.Running;

    /// <summary>出力フォルダを開ける（完了かつ結果あり）。</summary>
    public bool CanOpenFolder => Status == RenderJobStatus.Done && ResultPath is not null;
}
