using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace optimizerDuck.Common.Converters;

/// <summary>
///     Converts numeric input to a nullable double; the "Int" ConvertBack parameter is matched
///     ordinally, ignoring case. Invalid edits leave the source unchanged.
/// </summary>
public sealed class ObjectToNullableDoubleConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
            return null;

        if (value is double d)
            return d;

        if (value is float f)
            return (double)f;

        if (value is int i)
            return (double)i;

        if (value is long l)
            return (double)l;

        if (value is short sh)
            return (double)sh;

        if (value is byte b)
            return (double)b;

        if (value is decimal dec)
            return (double)dec;

        if (value is string s)
        {
            if (double.TryParse(s, NumberStyles.Any, culture, out var parsed))
                return parsed;
            return DependencyProperty.UnsetValue;
        }

        if (value.GetType() == typeof(object))
            return null;

        if (value is bool)
            return DependencyProperty.UnsetValue;

        if (value is IConvertible convertible)
        {
            try
            {
                return System.Convert.ToDouble(convertible, culture);
            }
            catch
            {
                return DependencyProperty.UnsetValue;
            }
        }

        return DependencyProperty.UnsetValue;
    }

    public object? ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture
    )
    {
        double number;
        switch (value)
        {
            case null:
                return null;
            case string text:
                if (string.IsNullOrWhiteSpace(text))
                    return null;
                if (!double.TryParse(text, NumberStyles.Any, culture, out number))
                    return DependencyProperty.UnsetValue;
                break;
            case double d:
                number = d;
                break;
            case float f:
                number = f;
                break;
            default:
                return value;
        }

        if (!double.IsFinite(number))
            return DependencyProperty.UnsetValue;

        if (parameter is not string p || !p.Equals("Int", StringComparison.OrdinalIgnoreCase))
            return number;

        var rounded = Math.Round(number);
        if (rounded is < int.MinValue or > int.MaxValue)
            return DependencyProperty.UnsetValue;

        return (int)rounded;
    }
}
