namespace SmashSnapShot.Wpf.Jobs;

/// <summary>
/// 報告をそのまま関数へ渡す <see cref="IProgress{T}"/>。<see cref="Progress{T}"/> と違い、生成時の同期コンテキストを捕まえない
/// （ジョブはワーカースレッドで動き、UI への中継はジョブキューが行うため）。
/// </summary>
internal sealed class CallbackProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

/// <summary>経過時間と進み具合から残りの目安を出す（進み具合が小さいうちは出さない）。</summary>
internal sealed class RemainingEstimator
{
    private const double MinFraction = 0.05;
    private readonly DateTime _started = DateTime.Now;

    public TimeSpan? Remaining(double fraction)
    {
        if (fraction < MinFraction || fraction >= 1)
        {
            return null;
        }

        var elapsed = DateTime.Now - _started;
        return TimeSpan.FromSeconds(elapsed.TotalSeconds * (1 - fraction) / fraction);
    }
}
