using System;
using System.Globalization;
using System.Windows.Data;

namespace WinDock.Converters;

/// <summary>
/// True when the bound value equals the ConverterParameter, compared as numbers when both parse (38 == "38"), else as
/// text. Marks the current choice in a menu of options, e.g. the dock size.
/// </summary>
public sealed class EqualsParameterConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null || parameter == null) return false;
        if (double.TryParse(System.Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double a) &&
            double.TryParse(System.Convert.ToString(parameter, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
        {
            return Math.Abs(a - b) < 0.5;
        }
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}
