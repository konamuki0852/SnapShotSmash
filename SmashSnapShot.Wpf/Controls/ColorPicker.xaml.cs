using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>簡易カラーピッカー。スウォッチ＋HEX入力で色(#RRGGBB)を選ぶ。</summary>
public partial class ColorPicker : UserControl
{
    private static readonly string[] Palette =
    {
        "FFFFFF", "000000", "E5484D", "3A68DE", "FFC53D", "46A758",
        "F76808", "8E4EC6", "00A2C7", "E93D82", "AAAAAA", "1E222A"
    };

    public static readonly DependencyProperty HexProperty =
        DependencyProperty.Register(nameof(Hex), typeof(string), typeof(ColorPicker),
            new FrameworkPropertyMetadata("FFFFFF",
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHexChanged));

    public string Hex
    {
        get => (string)GetValue(HexProperty);
        set => SetValue(HexProperty, value);
    }

    private Border? _swatch;

    public ColorPicker()
    {
        InitializeComponent();
        BuildSwatches();
        // ToggleButtonのテンプレートは構築直後はまだ適用されていないため、
        // Loadedで明示的に適用してからスウォッチ参照を取得する（取得漏れで色が反映されない不具合の修正）
        Loaded += (_, _) =>
        {
            Toggle.ApplyTemplate();
            _swatch = Toggle.Template.FindName("Swatch", Toggle) as Border;
            ApplyHex(Hex);
        };
    }

    private void BuildSwatches()
    {
        foreach (var hex in Palette)
        {
            var btn = new Button
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(3),
                Cursor = Cursors.Hand,
                Background = BrushFrom(hex),
                BorderBrush = (Brush)FindResource("LineBrush"),
                BorderThickness = new Thickness(1),
                Tag = hex
            };
            btn.Click += (_, _) =>
            {
                Hex = (string)btn.Tag;
                Toggle.IsChecked = false;
            };
            Swatches.Children.Add(btn);
        }
    }

    private void HexBox_KeyUp(object sender, KeyEventArgs e)
    {
        var text = HexBox.Text.Trim().TrimStart('#');
        if (text.Length == 6 && IsHex(text))
            Hex = text.ToUpperInvariant();
    }

    private static void OnHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ColorPicker)d).ApplyHex((string)e.NewValue);

    private void ApplyHex(string hex)
    {
        if (_swatch is not null)
            _swatch.Background = BrushFrom(hex);
        if (HexBox is not null && HexBox.Text.TrimStart('#').ToUpperInvariant() != hex)
            HexBox.Text = hex;
    }

    private static bool IsHex(string s) =>
        s.All(c => "0123456789abcdefABCDEF".Contains(c));

    private static Brush BrushFrom(string hex)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex.TrimStart('#'))!);
        }
        catch
        {
            return Brushes.Transparent;
        }
    }
}
