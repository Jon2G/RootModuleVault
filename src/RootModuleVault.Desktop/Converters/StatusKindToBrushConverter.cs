using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace RootModuleVault.Desktop.Converters;

public sealed class StatusKindToBrushConverter : IValueConverter
{
    private static readonly IBrush EnabledBrush = new SolidColorBrush(Color.Parse("#1E7E34"));
    private static readonly IBrush DisabledBrush = new SolidColorBrush(Color.Parse("#5A626A"));
    private static readonly IBrush PendingUpdateBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush PendingRemoveBrush = new SolidColorBrush(Color.Parse("#C42B1C"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (value as string) switch
        {
            "Disabled" => DisabledBrush,
            "PendingUpdate" => PendingUpdateBrush,
            "PendingRemove" => PendingRemoveBrush,
            _ => EnabledBrush
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
