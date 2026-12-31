using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace optimizerDuck.Common.Converters;

internal sealed class DiagnosticFlowDirectionConverter : IMultiValueConverter
{
    public object Convert(
        object[] values,
        Type targetType,
        object parameter,
        CultureInfo culture
    ) =>
        values is [string text, FlowDirection.RightToLeft]
        && text.AsSpan().ContainsAnyInRange('\u0590', '\u08FF')
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

    public object[] ConvertBack(
        object value,
        Type[] targetTypes,
        object parameter,
        CultureInfo culture
    ) => throw new NotSupportedException();
}
