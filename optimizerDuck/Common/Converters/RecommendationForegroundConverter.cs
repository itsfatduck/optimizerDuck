using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Customize.Models;
using Wpf.Ui.Appearance;

namespace optimizerDuck.Common.Converters;

public static class ThemeBrushes
{
    public static Brush Primary =>
        ThemeResource.Get<Brush>("TextFillColorPrimaryBrush") ?? Brushes.White;

    public static Brush Inverse =>
        ThemeResource.Get<Brush>("TextFillColorInverseBrush") ?? Brushes.White;

    public static Brush Secondary =>
        ThemeResource.Get<Brush>("TextFillColorSecondaryBrush") ?? Brushes.Gray;
}

/// <summary>
///     The theme binding refreshes the foreground when the active palette changes.
/// </summary>
public class RecommendationForegroundConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [RecommendationState state, ApplicationTheme, ..])
            return ThemeBrushes.Primary;

        return state is RecommendationState.On
            or RecommendationState.Experimental
            or RecommendationState.Depends
            ? ThemeBrushes.Inverse
            : ThemeBrushes.Primary;
    }

    public object[] ConvertBack(
        object value,
        Type[] targetTypes,
        object parameter,
        CultureInfo culture
    )
    {
        throw new NotSupportedException();
    }
}
