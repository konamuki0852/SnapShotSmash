using System.Windows.Threading;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// 段階的表示の手伝い（PRC-22 (4)・NFR-13）。DB の読み込みを UI スレッドの外で行い、画面へ 1 つ入れるごとに描画を挟む。
/// UI の同期コンテキストが無いとき（テスト）は、その場で読み、描画も挟まない（呼んだときに終わっている）。
/// </summary>
/// <param name="context">UI の同期コンテキスト（null ならその場で行う）。</param>
/// <param name="paint">描画を挟む処理の差し替え（テストで、各段階の表示を記録する）。</param>
public sealed class StagedLoader(SynchronizationContext? context, Func<Task>? paint = null)
{
    /// <summary>UI スレッドの外で読む（同期コンテキストが無ければその場で）。</summary>
    public Task<T> OffUiAsync<T>(Func<T> work) => context is null ? Task.FromResult(work()) : Task.Run(work);

    /// <summary>描画を挟む（入れた領域と「読み込み中」の印をその場で描かせる）。</summary>
    public async Task PaintAsync()
    {
        if (paint is not null)
        {
            await paint();
        }
        else if (context is not null)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
    }
}
