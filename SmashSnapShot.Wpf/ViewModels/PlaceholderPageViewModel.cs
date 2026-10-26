namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>
/// v2.0 への移行中、まだ作っていないページの代わりに出す見出しだけのページ（フェーズ C で各ページに置き換える）。
/// </summary>
public sealed record PlaceholderPageViewModel(string Title, string Description);
