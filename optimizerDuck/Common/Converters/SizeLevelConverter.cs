using System.Globalization;
using System.Windows.Data;

namespace optimizerDuck.Common.Converters;

public sealed class SizeLevelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            >= 100L * 1024 * 1024 => "Critical",
            >= 10L * 1024 * 1024 => "Caution",
            > 0L => "Success",
            _ => "Empty",
        };

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture
    ) => throw new NotSupportedException();
}
