using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Appearance;
using Wpf.Ui.Extensions;

namespace optimizerDuck.Common.Converters;

public sealed class ThemeToGitHubIconConverter : ThemeConverterBase<BitmapImage>
{
    private static readonly Lazy<BitmapImage> DarkIcon = new(() =>
        CreateFrozenIcon("GitHubLogoWhite.png")
    );

    private static readonly Lazy<BitmapImage> LightIcon = new(() =>
        CreateFrozenIcon("GitHubLogoBlack.png")
    );

    private static BitmapImage CreateFrozenIcon(string file)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(
            $"pack://application:,,,/optimizerDuck;component/Resources/Images/{file}"
        );
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public override object? Convert(
        object value,
        Type targetType,
        object parameter,
        CultureInfo culture
    )
    {
        // All contrast palettes share one theme enum. Follow the card's actual foreground.
        if (value is Color foreground)
            return foreground.GetLuminance() >= 50 ? DarkIcon.Value : LightIcon.Value;

        return base.Convert(value, targetType, parameter, culture);
    }

    protected override BitmapImage ConvertTheme(ApplicationTheme theme, object parameter) =>
        theme == ApplicationTheme.Dark ? DarkIcon.Value : LightIcon.Value;
}
