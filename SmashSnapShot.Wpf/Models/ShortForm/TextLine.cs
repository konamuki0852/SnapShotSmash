using CommunityToolkit.Mvvm.ComponentModel;

namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>
/// タイトル/コメントの1行。行ごとに文字・フォント・サイズ・色・2重縁取りを個別指定できる。
/// </summary>
public partial class TextLine : ObservableObject
{
    [ObservableProperty] private string text = "";
    [ObservableProperty] private string fontFamily = "Yu Gothic UI";
    [ObservableProperty] private double fontSize = 64;
    [ObservableProperty] private string color = "FFFFFF";
    [ObservableProperty] private string strokeColor = "000000";
    [ObservableProperty] private double strokeThickness = 0;
    [ObservableProperty] private string stroke2Color = "FFFFFF";
    [ObservableProperty] private double stroke2Thickness = 0;

    // 行の位置オフセット（1080x1920キャンバス基準の px。中央基準から水平/垂直に移動）
    [ObservableProperty] private double offsetX = 0;
    [ObservableProperty] private double offsetY = 0;
}
