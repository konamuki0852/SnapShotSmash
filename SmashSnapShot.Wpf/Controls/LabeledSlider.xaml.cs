using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// ラベル＋スライダー＋数値入力ボックス＋単位を1行にまとめた部品。
/// スライダーとテキストボックスは Value で双方向同期し、整数値を直接入力できる。
/// IsPercent=true のときは入力欄を「%表示の整数」にし、Value(0〜1.5等の倍率)と相互変換する。
/// </summary>
public partial class LabeledSlider : UserControl
{
    private bool _updating;

    public LabeledSlider()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshText();
    }

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(LabeledSlider), new PropertyMetadata(""));
    public static readonly DependencyProperty UnitProperty =
        DependencyProperty.Register(nameof(Unit), typeof(string), typeof(LabeledSlider), new PropertyMetadata(""));
    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(LabeledSlider), new PropertyMetadata(0.0));
    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(LabeledSlider), new PropertyMetadata(100.0));
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(LabeledSlider),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnDisplayChanged));
    public static readonly DependencyProperty LabelWidthProperty =
        DependencyProperty.Register(nameof(LabelWidth), typeof(double), typeof(LabeledSlider), new PropertyMetadata(120.0));
    public static readonly DependencyProperty IsPercentProperty =
        DependencyProperty.Register(nameof(IsPercent), typeof(bool), typeof(LabeledSlider), new PropertyMetadata(false, OnDisplayChanged));

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double LabelWidth { get => (double)GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }
    public bool IsPercent { get => (bool)GetValue(IsPercentProperty); set => SetValue(IsPercentProperty, value); }

    private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LabeledSlider)d).RefreshText();

    /// <summary>Value から入力欄の表示文字列を更新する。</summary>
    private void RefreshText()
    {
        if (Box is null) return;
        _updating = true;
        Box.Text = IsPercent ? Math.Round(Value * 100).ToString("0") : Value.ToString("0");
        _updating = false;
    }

    private void Box_LostFocus(object sender, RoutedEventArgs e) => Commit();

    private void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
    }

    /// <summary>入力欄の文字列を解析して Value に反映する（範囲内にクランプ）。</summary>
    private void Commit()
    {
        if (_updating || Box is null) return;
        if (double.TryParse(Box.Text, out var v))
        {
            var val = IsPercent ? v / 100.0 : v;
            Value = Math.Clamp(val, Minimum, Maximum);
        }
        RefreshText(); // 不正入力や正規化を表示に反映
    }
}
