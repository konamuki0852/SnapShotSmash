using System.Windows.Controls;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// 1080x1920のオーバーレイ（上タイトル帯／下コメント帯、中央は透過で映像が見える）。
/// プレビューでMediaElementの上に重ね、書き出し時はRenderTargetBitmapで透過PNG化する。
/// 同一コントロールを使うことでプレビューと出力が一致する。
/// </summary>
public partial class ShortFormOverlay : UserControl
{
    public ShortFormOverlay()
    {
        InitializeComponent();
    }
}
