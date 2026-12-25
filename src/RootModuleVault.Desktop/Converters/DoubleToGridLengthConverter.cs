using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace RootModuleVault.Desktop.Converters;

public sealed class DoubleToGridLengthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is double d && !double.IsNaN(d) && !double.IsInfinity(d) && d >= 0)
            return new GridLength(d, GridUnitType.Pixel);

        return new GridLength(200, GridUnitType.Pixel);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is GridLength gl && gl.IsAbsolute)
            return gl.Value;

        return BindingOperations.DoNothing;
    }
}
