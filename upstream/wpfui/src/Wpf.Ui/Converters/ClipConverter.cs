// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Data;

namespace Wpf.Ui.Converters;

public class ClipConverter : IMultiValueConverter
{
    /// <inheritdoc />
    public object Convert(object?[]? values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (
            values is not [double width, double height, double percentage]
            || !double.IsFinite(width)
            || !double.IsFinite(height)
            || !double.IsFinite(percentage)
            || width < 0
            || height < 0
        )
        {
            return DependencyProperty.UnsetValue;
        }

        double clippedWidth = width * Math.Clamp(percentage, 0d, 1d);
        return new RectangleGeometry(new Rect(0, 0, clippedWidth, height));
    }

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
