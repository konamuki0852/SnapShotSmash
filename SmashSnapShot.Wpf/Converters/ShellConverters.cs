using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Converters;

/// <summary>
/// 列挙値がパラメータ（名前）と一致すれば true。双方向で、true に戻されたときだけその値を書き戻す
/// （左ナビの RadioButton と表示中ページの対応）。
/// </summary>
public class EnumEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Enum e && parameter is string name && e.ToString() == name;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && parameter is string name ? Enum.Parse(targetType, name) : Binding.DoNothing;
}

/// <summary>列挙値 ⇔ セグメント・選択欄の番号（列挙値の数値をそのまま番号にする）。</summary>
public class EnumToIndexConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Enum e ? System.Convert.ToInt32(e, CultureInfo.InvariantCulture) : -1;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int index && index >= 0 ? Enum.ToObject(targetType, index) : Binding.DoNothing;
}

/// <summary>bool ⇔ 2 択のセグメントの番号（false=0・true=1）。</summary>
public class BoolToIndexConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? 1 : 0;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is 1;
}

/// <summary>正の数なら Visible（0 件のバッジを隠す）。パラメータ "Invert" で 0 件のときだけ Visible（空の案内）。</summary>
public class PositiveToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is int n && n > 0) != parameter is "Invert" ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>列挙値がパラメータ（名前）と一致すれば Visible。</summary>
public class EnumToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Enum e && parameter is string name && e.ToString() == name ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>bool(false)=Visible</summary>
public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// ジョブの状態と進捗（State, Progress の順の MultiBinding）→ 状況の文言。パラメータ "Short" で左ナビ用の短い形。
/// </summary>
public class JobStatusTextConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not JobState state)
        {
            return "";
        }

        var progress = values[1] as JobProgress;
        return parameter is "Short" ? JobDisplay.ShortStatusText(state, progress) : JobDisplay.StatusText(state, progress);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>ジョブの種類 → 完了後に結果を見に行くリンクの文言。</summary>
public class JobResultLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is JobKind kind ? JobDisplay.ResultActionLabel(kind) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>文字の差し込みの語を値に置き換える（Text, TokenValues の順の MultiBinding。値が無ければ文字のまま）。</summary>
public class TokenTextConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var text = values.Length > 0 ? values[0] as string ?? "" : "";
        return values.Length > 1 && values[1] is TokenValues tokens ? TokenResolver.Resolve(text, tokens) : text;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>例外 → 利用者向けの文言（パラメータ "Summary"／"Hint"／"Detail"）。</summary>
public class ErrorTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not Exception ex)
        {
            return "";
        }

        var (summary, hint, detail) = FriendlyError.Describe(ex);
        return parameter switch
        {
            "Hint" => hint,
            "Detail" => detail,
            _ => summary,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
