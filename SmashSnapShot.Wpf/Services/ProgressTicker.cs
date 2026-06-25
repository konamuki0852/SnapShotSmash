namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 進捗をリアルタイムに算出・通知せず、「**開始時** / **処理中は1秒ごと** / **完了時**」の3タイミングだけ
/// 通知するためのヘルパー。処理側はカウンタ等の値を更新するだけにし、ここの Timer が1秒ごとに
/// <c>onTick</c> を呼んで現在値を通知する。<see cref="Dispose"/> で Timer を止め <c>onComplete</c> を通知する。
/// </summary>
internal sealed class ProgressTicker : IDisposable
{
    private readonly Action? _onComplete;
    private readonly Timer? _timer;
    private volatile bool _stopped;

    /// <param name="onStart">開始時に1回（通常は 0% / 0件 を通知）。</param>
    /// <param name="onTick">処理中、1秒ごとに現在値を通知。</param>
    /// <param name="onComplete">完了時に1回（通常は 100% / 全件 を通知）。</param>
    public ProgressTicker(Action? onStart, Action? onTick, Action? onComplete)
    {
        _onComplete = onComplete;
        onStart?.Invoke();
        if (onTick is not null)
            _timer = new Timer(_ => { if (!_stopped) onTick(); }, null, 1000, 1000);
    }

    public void Dispose()
    {
        _stopped = true;
        _timer?.Dispose();
        _onComplete?.Invoke();
    }
}
