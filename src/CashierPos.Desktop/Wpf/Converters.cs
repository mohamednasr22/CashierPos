using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CashierPos.Desktop.Wpf;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not Visibility.Visible;
}

/// <summary>Arabic → RightToLeft for the whole window.</summary>
public sealed class BoolToFlowDirectionConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is FlowDirection.RightToLeft;
}
