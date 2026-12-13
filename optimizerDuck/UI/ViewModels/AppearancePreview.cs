using System.Globalization;
using System.Windows.Input;
using optimizerDuck.Services.Configuration;
using Wpf.Ui.Appearance;

namespace optimizerDuck.UI.ViewModels;

internal static class AppearancePreview
{
    internal static void ApplyCulture(string name)
    {
        if (name == Loc.CurrentCulture.Name)
            return;

        var cursor = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo(name));
        }
        finally
        {
            Mouse.OverrideCursor = cursor;
        }
    }

    internal static void ApplyTheme(ApplicationTheme theme)
    {
        ApplicationThemeManager.Apply(theme, updateAccent: false);
        App.ApplyAccentFor(theme);
    }
}
