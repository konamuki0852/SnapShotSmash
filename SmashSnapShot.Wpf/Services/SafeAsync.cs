namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// <c>async void</c> イベントハンドラを安全に実行するためのヘルパ（SafeFireAndForget パターン）。
/// </summary>
/// <remarks>
/// <para>
/// <c>async void</c> のメソッドで発生した例外は呼び出し元（イベント発火元）で捕捉できず、
/// 同期コンテキストへ再送出されて<b>未処理例外</b>となり、アプリ全体を巻き込んで落とす。
/// そのため、イベントハンドラの本体は直接 <c>async void</c> に書かず、本メソッドに包む。
/// </para>
/// <para>
/// 本メソッド内の唯一の <c>async void</c> が例外を try/catch で受け止め、ログに記録して
/// アプリを継続させる。想定内の失敗（一覧読込の失敗など）で「予期しないエラー」ダイアログを
/// 出さないための一元的な防波堤。
/// </para>
/// </remarks>
public static class SafeAsync
{
    /// <summary>
    /// 非同期の本体 <paramref name="body"/> を実行する。例外は <paramref name="context"/> 付きで
    /// ログに記録し、アプリを落とさない（握りつぶす）。
    /// </summary>
    /// <param name="body">イベントハンドラの本体（await するとよい）。</param>
    /// <param name="context">ログに残す発生箇所（例 "SettingsPageView.ShowOcrImages_Click"）。</param>
    public static async void Run(Func<Task> body, string context)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            await body();
        }
        catch (Exception ex)
        {
            AppLog.Error(context, ex);
        }
    }
}
