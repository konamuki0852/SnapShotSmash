namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>確認の選択肢 1 つ（<see cref="Key"/> が答えになる）。</summary>
public sealed record PromptChoice(string Key, string Label, bool IsPrimary = false);

/// <summary>
/// ページの上に重ねて出す確認（同名ファイルの方針・容量不足の警告・解析し直しなど）。選ばれた選択肢のキーを返す
/// （閉じた・取り消したときは null）。<paramref name="optionLabel"/> を渡すとチェック欄を 1 つ出す（既定オフ）。
/// </summary>
public sealed class Prompt(string title, string message, IReadOnlyList<PromptChoice> choices, string? optionLabel = null)
{
    private readonly TaskCompletionSource<string?> _answer = new();

    public string Title { get; } = title;

    public string Message { get; } = message;

    /// <summary>チェック欄の文言（無ければ出さない）。</summary>
    public string? OptionLabel { get; } = optionLabel;

    /// <summary>チェック欄の状態（画面から書き戻す）。</summary>
    public bool IsOptionChecked { get; set; }

    /// <summary>選択肢（主ボタンは 1 つだけ <see cref="PromptChoice.IsPrimary"/>）。取り消しは別に出す。</summary>
    public IReadOnlyList<PromptChoice> Choices { get; } = choices;

    public Task<string?> Answer => _answer.Task;

    public void Choose(string? key) => _answer.TrySetResult(key);
}
