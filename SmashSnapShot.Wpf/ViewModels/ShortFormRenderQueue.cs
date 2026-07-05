using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Channels;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// ショート書き出しを「1件ずつ・追加順（FIFO）」にバックグラウンド実行するキュー（シングルトン）。
/// エディタとは独立して動くため、書き出し中も次の動画の編集・追加投入ができる。
/// ジョブの状態更新は UI スレッド（Dispatcher）で行い、UIバインドを安全にする。
/// </summary>
public sealed class ShortFormRenderQueue
{
    /// <summary>アプリ全体で共有する単一のキュー。</summary>
    public static ShortFormRenderQueue Instance { get; } = new();

    private readonly ShortFormRenderService _render = new();
    private readonly VideoCutterService _cutter = new();
    private readonly Channel<ShortFormRenderJob> _channel = Channel.CreateUnbounded<ShortFormRenderJob>();

    /// <summary>キュー上の全ジョブ（UIバインド用。UIスレッドから操作する）。</summary>
    public ObservableCollection<ShortFormRenderJob> Jobs { get; } = new();

    // 処理はバックグラウンドスレッドで回す（UIスレッドのコンテキストを捕捉しない）。UI更新は OnUi 経由。
    private ShortFormRenderQueue() => _ = Task.Run(ConsumeLoopAsync);

    /// <summary>ジョブを末尾に追加し、処理を予約する（UIスレッドから呼ぶ）。</summary>
    public void Enqueue(ShortFormRenderJob job)
    {
        Jobs.Add(job);
        _channel.Writer.TryWrite(job);
    }

    // 追加順に1件ずつ取り出して処理する（単一コンシューマ＝逐次実行）。
    private async Task ConsumeLoopAsync()
    {
        await foreach (var job in _channel.Reader.ReadAllAsync())
            await ProcessAsync(job);
    }

    private async Task ProcessAsync(ShortFormRenderJob job)
    {
        try
        {
            job.Cts.Token.ThrowIfCancellationRequested();
            OnUi(() => { job.Status = RenderJobStatus.Running; job.StatusText = "書き出し中..."; });

            var progress = new Progress<int>(p => OnUi(() => job.Progress = p));
            await _render.RenderAsync(job.Request, progress, job.Cts.Token);

            // 出力動画のカバー画像（本動画の指定時刻フレーム）を埋め込む
            try
            {
                var cover = Path.Combine(AppPaths.EnsureShortFormTempDir(), $"cover_{Guid.NewGuid():N}.jpg");
                await _cutter.ExtractFrameAsync(job.Request.InputPath, job.ThumbnailTime, cover, 1280);
                if (File.Exists(cover))
                {
                    // ファイル管理用の軽量サムネとして先に複製保存してから、mp4への埋め込み・削除を行う
                    ManagedThumbnailPaths.TryPersist(job.Request.OutputPath, cover);
                    await _cutter.EmbedThumbnailAsync(job.Request.OutputPath, cover);
                    try { File.Delete(cover); } catch { }
                }
            }
            catch { /* サムネ埋め込み失敗でも本体は成功扱い */ }

            OnUi(() =>
            {
                job.Progress = 100;
                job.ResultPath = job.Request.OutputPath;
                job.Status = RenderJobStatus.Done;
                job.StatusText = "完了";
            });

            // 作成ファイル（ショート）として登録（ファイル管理で一覧／アップロード状態を管理）
            AppSettings.Instance.RegisterManagedFile(job.Request.OutputPath, ManagedFileKinds.Short);
            // 元動画（カット）に「ショート化済み」を自動で付ける（登録があれば）
            AppSettings.Instance.MarkShorted(job.Request.InputPath);
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(job.Request.OutputPath)) File.Delete(job.Request.OutputPath); } catch { }
            OnUi(() => { job.Status = RenderJobStatus.Canceled; job.StatusText = "キャンセルしました"; });
        }
        catch (Exception ex)
        {
            AppLog.Error("QueueRender", ex);
            var (summary, hint, _) = FriendlyError.Describe(ex);
            var msg = string.IsNullOrEmpty(hint) ? summary : $"{summary} {hint}";
            OnUi(() => { job.Status = RenderJobStatus.Failed; job.StatusText = msg; });
        }
        finally
        {
            foreach (var f in job.OwnedTempFiles) { try { File.Delete(f); } catch { } }
        }
    }

    // UIバインドされた状態は必ずUIスレッドで更新する。
    private static void OnUi(Action action)
    {
        var app = System.Windows.Application.Current;
        if (app is null) action();
        else app.Dispatcher.Invoke(action);
    }
}
