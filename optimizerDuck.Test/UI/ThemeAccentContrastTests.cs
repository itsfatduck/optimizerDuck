using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using optimizerDuck.Domain.Configuration;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using static optimizerDuck.Test.UI.StaThread;
using Button = Wpf.Ui.Controls.Button;

namespace optimizerDuck.Test.UI;

public class ThemeAccentContrastTests
{
    [Fact]
    public Task SwitchingDarkToLight_UpdatesLivePrimaryButtonAndHyperlinkWithReadableContrast() =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;

            var themesDict = new ThemesDictionary { Theme = ApplicationTheme.Dark };
            var window = new Window();
            window.Resources.MergedDictionaries.Add(themesDict);
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());

            var button = new Button { Appearance = ControlAppearance.Primary, Content = "Accept" };
            var hyperlink = new HyperlinkButton { Content = "Terms of Service" };
            var panel = new StackPanel();
            panel.Children.Add(button);
            panel.Children.Add(hyperlink);
            window.Content = panel;

            button.ApplyTemplate();
            hyperlink.ApplyTemplate();

            App.RefreshAccentBrushes(window.Resources, ApplicationTheme.Dark);

            Assert.Equal(
                Color.FromRgb(255, 186, 50),
                Assert.IsType<SolidColorBrush>(button.Background).Color
            );
            Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(button.Foreground).Color);
            Assert.Equal(
                Color.FromRgb(255, 186, 50),
                Assert.IsType<SolidColorBrush>(hyperlink.Foreground).Color
            );

            themesDict.Theme = ApplicationTheme.Light;
            App.RefreshAccentBrushes(window.Resources, ApplicationTheme.Light);

            var lightBg = Assert.IsType<SolidColorBrush>(button.Background).Color;
            var lightFg = Assert.IsType<SolidColorBrush>(button.Foreground).Color;
            var lightLink = Assert.IsType<SolidColorBrush>(hyperlink.Foreground).Color;

            Assert.Equal(Color.FromRgb(168, 74, 0), lightBg);
            Assert.Equal(Colors.White, lightFg);
            Assert.Equal(Color.FromRgb(153, 73, 0), lightLink);

            Assert.True(ContrastRatio(lightFg, lightBg) >= 4.5);
            Assert.True(ContrastRatio(lightLink, Colors.White) >= 4.5);

            themesDict.Theme = ApplicationTheme.Dark;
            App.RefreshAccentBrushes(window.Resources, ApplicationTheme.Dark);

            Assert.Equal(
                Color.FromRgb(255, 186, 50),
                Assert.IsType<SolidColorBrush>(button.Background).Color
            );
            Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(button.Foreground).Color);
            App.RefreshAccentBrushes(window.Resources, ApplicationTheme.Dark, AccentMode.Blue);
            Assert.Equal(
                Color.FromRgb(96, 205, 255),
                Assert.IsType<SolidColorBrush>(button.Background).Color
            );

            App.RefreshAccentBrushes(window.Resources, ApplicationTheme.Dark, AccentMode.Windows);
            Assert.Equal(
                ApplicationAccentColorManager.GetColorizationColor(),
                window.Resources["SystemAccentColor"]
            );
            Assert.Equal(3, window.Resources.MergedDictionaries.Count);
            Assert.Null(Application.Current);

            window.Close();
            return Task.CompletedTask;
        });

    [Fact]
    public Task SecondaryText_FollowsThemeChangesWithoutRecreatingTheLabel() =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;

            var theme = new ThemesDictionary { Theme = ApplicationTheme.Dark };
            var label = new Wpf.Ui.Controls.TextBlock { Text = "Publisher" };
            var dictionaries = label.Resources.MergedDictionaries;
            dictionaries.Add(theme);
            dictionaries.Add(new ControlsDictionary());
            dictionaries.Add(
                new ResourceDictionary
                {
                    Source = new Uri(
                        "pack://application:,,,/optimizerDuck;component/UI/Styles/FluentDesign.xaml"
                    ),
                }
            );
            label.Style = (Style)label.FindResource("SecondaryTextStyle");

            Color Foreground() => Assert.IsType<SolidColorBrush>(label.Foreground).Color;
            Color Secondary() =>
                Assert
                    .IsType<SolidColorBrush>(label.FindResource("TextFillColorSecondaryBrush"))
                    .Color;

            var dark = Secondary();
            Assert.Equal(dark, Foreground());
            theme.Theme = ApplicationTheme.Light;
            Assert.NotEqual(dark, Secondary());
            Assert.Equal(Secondary(), Foreground());
            theme.Theme = ApplicationTheme.Dark;
            Assert.Equal(dark, Foreground());

            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("HC1")]
    [InlineData("HC2")]
    [InlineData("HCBlack")]
    [InlineData("HCWhite")]
    public Task HighContrast_UsesTheActivePaletteBetweenDarkAndLight(string palette) =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;

            var theme = new ThemesDictionary { Theme = ApplicationTheme.Dark };
            var window = new Window();
            var resources = window.Resources;
            var marker = new object();
            resources["Other"] = marker;
            resources.MergedDictionaries.Add(theme);
            resources.MergedDictionaries.Add(new ControlsDictionary());
            var button = new Button { Appearance = ControlAppearance.Primary };
            var link = new HyperlinkButton();
            var toggle = new ToggleSwitch { IsChecked = true };
            window.Content = new StackPanel { Children = { button, link, toggle } };
            button.ApplyTemplate();
            link.ApplyTemplate();
            toggle.ApplyTemplate();

            static Color ColorOf(object brush) => Assert.IsType<SolidColorBrush>(brush).Color;

            App.RefreshAccentBrushes(resources, ApplicationTheme.Dark);
            Assert.Equal(Color.FromRgb(246, 167, 27), ColorOf(button.PressedBackground));
            Assert.Equal(Color.FromRgb(255, 202, 84), ColorOf(toggle.Background));

            theme.Source = new Uri(
                $"pack://application:,,,/Wpf.Ui;component/Resources/Theme/{palette}.xaml"
            );
            App.RefreshAccentBrushes(resources, ApplicationTheme.HighContrast);

            var highlight = ColorOf(theme["SystemColorHighlightColorBrush"]);
            Assert.Equal(highlight, ColorOf(button.Background));
            Assert.Equal(
                ColorOf(theme["SystemColorHighlightTextColorBrush"]),
                ColorOf(button.Foreground)
            );
            Assert.Equal(ColorOf(theme["SystemColorHotlightColorBrush"]), ColorOf(link.Foreground));
            Assert.Equal(highlight, ColorOf(toggle.Background));
            Assert.Equal(2, resources.MergedDictionaries.Count);
            Assert.Equal(highlight, ColorOf(resources["SystemFillColorAttentionBrush"]));
            Assert.Same(
                theme["ToggleSwitchStrokeOnPointerOver"],
                resources["ToggleSwitchStrokeOnPointerOver"]
            );
            Assert.Same(marker, resources["Other"]);
            Assert.Single(resources.Keys);

            theme.Theme = ApplicationTheme.Light;
            App.RefreshAccentBrushes(resources, ApplicationTheme.Light);

            Assert.Equal(Color.FromRgb(168, 74, 0), ColorOf(button.Background));
            Assert.Equal(Color.FromRgb(153, 73, 0), ColorOf(link.Foreground));
            Assert.Equal(Color.FromRgb(168, 74, 0), ColorOf(toggle.Background));
            Assert.Equal(Color.FromRgb(153, 73, 0), ColorOf(button.MouseOverBackground));
            var pressed = ColorOf(button.PressedBackground);
            Assert.Equal(Color.FromRgb(136, 65, 0), pressed);
            Assert.Equal(Colors.White, ColorOf(button.PressedForeground));
            Assert.True(ContrastRatio(Colors.White, pressed) >= 4.5);
            Assert.Equal(3, resources.MergedDictionaries.Count);
            Assert.Same(marker, resources["Other"]);
            Assert.Single(resources.Keys);
            window.Close();
            return Task.CompletedTask;
        });

    [Fact]
    public Task ProgressAndSizeIndicators_UseTheCurrentPaletteWithoutNewValues() =>
        RunInStaThreadAsync(() =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var window = new Window();
            try
            {
                var theme = new ThemesDictionary { Theme = ApplicationTheme.Dark };
                var resources = window.Resources;
                resources.MergedDictionaries.Add(theme);
                resources.MergedDictionaries.Add(new ControlsDictionary());
                resources.MergedDictionaries.Add(
                    new ResourceDictionary
                    {
                        Source = new Uri(
                            "pack://application:,,,/optimizerDuck;component/UI/Styles/FluentDesign.xaml"
                        ),
                    }
                );
                var usage = new ProgressBar { Value = 35 };
                var progress = new ProgressBar { Value = 35 };
                var badge = new Border { DataContext = new { SizeBytes = 10L << 20 } };
                window.Content = new StackPanel { Children = { usage, progress, badge } };
                badge.SetResourceReference(FrameworkElement.StyleProperty, "SizeBadgeStyle");
                badge.ApplyTemplate();
                usage.SetResourceReference(FrameworkElement.StyleProperty, "UsageBarStyle");
                usage.ApplyTemplate();
                progress.ApplyTemplate();

                static Color ColorOf(object brush) => Assert.IsType<SolidColorBrush>(brush).Color;

                App.RefreshAccentBrushes(resources, ApplicationTheme.Dark);
                Assert.Equal(
                    ColorOf(theme["SystemFillColorSuccessBrush"]),
                    ColorOf(usage.Foreground)
                );

                theme.Theme = ApplicationTheme.Light;
                App.RefreshAccentBrushes(resources, ApplicationTheme.Light);
                Assert.Equal(
                    ColorOf(theme["SystemFillColorSuccessBrush"]),
                    ColorOf(usage.Foreground)
                );
                Assert.Equal(
                    ColorOf(resources["SystemAccentColorPrimaryBrush"]),
                    ColorOf(progress.Foreground)
                );
                Assert.Equal(
                    ColorOf(theme["SystemFillColorCautionBrush"]),
                    ColorOf(badge.Background)
                );
                Assert.Equal(35, usage.Value);
                Assert.Equal(35, progress.Value);

                usage.Value = 50;
                Assert.Equal(
                    ColorOf(theme["SystemFillColorCautionBrush"]),
                    ColorOf(usage.Foreground)
                );
                usage.Value = 80;
                Assert.Equal(
                    ColorOf(theme["SystemFillColorCriticalBrush"]),
                    ColorOf(usage.Foreground)
                );

                theme.Source = new Uri(
                    "pack://application:,,,/Wpf.Ui;component/Resources/Theme/HCWhite.xaml"
                );
                App.RefreshAccentBrushes(resources, ApplicationTheme.HighContrast);
                var highlight = ColorOf(theme["SystemColorHighlightColorBrush"]);
                Assert.Equal(highlight, ColorOf(usage.Foreground));
                Assert.Equal(highlight, ColorOf(progress.Foreground));
                Assert.Equal(highlight, ColorOf(badge.Background));
                usage.Value = 49.99;
                Assert.Equal(highlight, ColorOf(usage.Foreground));

                theme.Theme = ApplicationTheme.Dark;
                App.RefreshAccentBrushes(resources, ApplicationTheme.Dark);
                Assert.Equal(
                    ColorOf(theme["SystemFillColorCautionBrush"]),
                    ColorOf(badge.Background)
                );
                badge.DataContext = new { SizeBytes = 100L << 20 };
                Assert.Equal(
                    ColorOf(theme["SystemFillColorCriticalBrush"]),
                    ColorOf(badge.Background)
                );
                badge.DataContext = new { SizeBytes = 1L };
                Assert.Equal(
                    ColorOf(theme["SystemFillColorSuccessBrush"]),
                    ColorOf(badge.Background)
                );
                badge.DataContext = new { SizeBytes = 0L };
                Assert.Equal(0, ColorOf(badge.Background).A);
            }
            finally
            {
                window.Close();
            }
            return Task.CompletedTask;
        });

    private static double ContrastRatio(Color foreground, Color background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }
}
