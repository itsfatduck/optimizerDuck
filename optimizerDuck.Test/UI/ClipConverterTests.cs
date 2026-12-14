using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Converters;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class ClipConverterTests
{
    [Fact]
    public Task InvalidInputs_ReturnUnsetValueSoTheBindingCanFallBack() =>
        RunInStaThreadAsync(() =>
        {
            object?[]?[] invalid =
            [
                null,
                [],
                [20d, 20d, null],
                [DependencyProperty.UnsetValue, 20d, 0.5d],
                [20d, "20", 0.5d],
                [20d, 20d, double.NaN],
                [20d, double.PositiveInfinity, 1d],
                [double.NaN, 20d, 1d],
                [20d, -1d, 0.5d],
                [-1d, 20d, 1d],
                [20d, 20d, double.NegativeInfinity],
            ];
            foreach (var values in invalid)
                Assert.Same(DependencyProperty.UnsetValue, Convert(values));
            return Task.CompletedTask;
        });

    [Fact]
    public Task ResizeAndAnimation_ClipEachFrameIndependently() =>
        RunInStaThreadAsync(() =>
        {
            var first = Assert.IsType<RectangleGeometry>(Convert([30d, 20d, 0.25d]));
            var resized = Assert.IsType<RectangleGeometry>(Convert([40d, 10d, 0.5d]));
            Assert.Equal(new Rect(0, 0, 7.5, 20), first.Rect);
            Assert.Equal(new Rect(0, 0, 20, 10), resized.Rect);
            Assert.Equal(
                0,
                Assert.IsType<RectangleGeometry>(Convert([40d, 10d, -0.1d])).Rect.Width
            );
            Assert.Equal(
                40,
                Assert.IsType<RectangleGeometry>(Convert([40d, 10d, 1.1d])).Rect.Width
            );
            return Task.CompletedTask;
        });

    private static object Convert(object?[]? values) =>
        new ClipConverter().Convert(
            values,
            typeof(Geometry),
            string.Empty,
            CultureInfo.InvariantCulture
        );
}
