using System.Globalization;
using System.Windows;
using System.Windows.Data;
using optimizerDuck.Domain.Abstractions;

namespace optimizerDuck.UI.Pages.Optimizations;

internal sealed class CardVisibilityConverter : IMultiValueConverter
{
    public object Convert(
        object[] values,
        Type targetType,
        object parameter,
        CultureInfo culture
    ) =>
        values is [IOptimization item, IReadOnlySet<IOptimization> visible]
        && visible.Contains(item)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object[] ConvertBack(
        object value,
        Type[] targetTypes,
        object parameter,
        CultureInfo culture
    ) => throw new NotSupportedException();
}
