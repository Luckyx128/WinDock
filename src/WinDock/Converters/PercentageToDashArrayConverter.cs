using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace WinDock.Converters;

[ValueConversion(typeof(double), typeof(DoubleCollection))]
public sealed class PercentageToDashArrayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double percent = 0.0;
        if (value is double d) percent = d;
        else if (value is float f) percent = f;
        else if (value is int i) percent = i;
        else if (value is long l) percent = l;

        percent = Math.Clamp(percent, 0.0, 100.0);

        double diameter = 60.0;
        double thickness = 4.0;

        if (parameter is string paramStr)
        {
            var parts = paramStr.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1 && double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out double dVal))
                diameter = dVal;
            if (parts.Length >= 2 && double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out double tVal))
                thickness = tVal;
        }

        if (thickness <= 0.0) thickness = 1.0;
        double effectiveDiameter = Math.Max(1.0, diameter - thickness);
        double circumference = Math.PI * effectiveDiameter;
        double perimeterUnits = circumference / thickness;

        if (percent <= 0.01)
        {
            return new DoubleCollection { 0.0, 2000.0 };
        }

        if (percent >= 99.95)
        {
            return new DoubleCollection { perimeterUnits + 2.0, 0.0 };
        }

        double filled = (percent / 100.0) * perimeterUnits;
        double empty = Math.Max(0.001, perimeterUnits - filled + 1000.0);

        return new DoubleCollection { filled, empty };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
