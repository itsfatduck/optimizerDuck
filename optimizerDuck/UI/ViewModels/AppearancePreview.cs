using System.Globalization;
using System.Windows;
using System.Windows.Input;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Services.Configuration;
using Wpf.Ui;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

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

    internal static void ApplyMotion(MotionMode mode, Window? window = null)
    {
        window ??= UiApplication.Current.MainWindow;
        if (window is null)
            return;

        if (mode is MotionMode.On or MotionMode.Off)
            Motion.SetIsEnabled(window, mode == MotionMode.On);
        else
            window.SetResourceReference(
                Motion.IsEnabledProperty,
                SystemParameters.ClientAreaAnimationKey
            );
    }
}
