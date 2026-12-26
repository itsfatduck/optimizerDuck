using System.Globalization;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Data;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class BooleanResourceTests
{
    [Fact]
    public Task BooleanResources_KeepBothDirectionsAndNullFallbacks() =>
        RunInStaThreadAsync(() =>
        {
            _ = PackUriHelper.UriSchemePack;
            var resources = (ResourceDictionary)
                Application.LoadComponent(
                    new Uri("/optimizerDuck;component/UI/Styles/Converters.xaml", UriKind.Relative)
                );

            string[] names =
            [
                "BooleanToVisibilityConverter",
                "BoolToVis",
                "BoolToVisibilityConverter",
            ];
            foreach (var name in names)
            {
                Check(name, Visibility.Visible, Visibility.Collapsed);
                Check($"Inverse{name}", Visibility.Collapsed, Visibility.Visible);
            }

            Check("InverseBooleanConverter", false, true);
            return Task.CompletedTask;

            void Check(string name, object whenTrue, object whenFalse)
            {
                var converter = Assert.IsAssignableFrom<IValueConverter>(resources[name]);
                var type = whenTrue.GetType();
                var culture = CultureInfo.InvariantCulture;
                Assert.Equal(whenTrue, converter.Convert(true, type, null, culture));
                Assert.Equal(whenFalse, converter.Convert(false, type, null, culture));
                Assert.Equal(whenFalse, converter.Convert(null, type, null, culture));
                Assert.Equal(true, converter.ConvertBack(whenTrue, typeof(bool), null, culture));
                Assert.Equal(false, converter.ConvertBack(whenFalse, typeof(bool), null, culture));
                Assert.Equal(false, converter.ConvertBack(null, typeof(bool), null, culture));
            }
        });
}
