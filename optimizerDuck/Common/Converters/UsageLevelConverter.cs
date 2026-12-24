using System.Globalization;
using System.Windows.Data;

namespace optimizerDuck.Common.Converters;

public sealed class UsageLevelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            >= 80d => "Critical",
            >= 50d => "Caution",
            _ => "Success",
        };

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture
    ) => throw new NotSupportedException();
}
