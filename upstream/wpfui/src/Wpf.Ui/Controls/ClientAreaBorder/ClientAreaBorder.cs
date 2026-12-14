// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Shell;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;
using Wpf.Ui.Appearance;

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

/// <summary>
/// If you use <see cref="WindowChrome"/> to extend the UI elements to the non-client area, you can include this container
/// in the template of <see cref="Window"/> so that the content inside automatically fills the client area.
/// Using this container can let you get rid of various margin adaptations done in
/// Setter/Trigger of the style of <see cref="Window"/> when the window state changes.
/// </summary>
/// <example>
/// <code lang="xml">
/// &lt;Style
///     x:Key="MyWindowCustomStyle"
///     BasedOn="{StaticResource {x:Type Window}}"
///     TargetType="{x:Type controls:FluentWindow}"&gt;
///     &lt;Setter Property="Template" &gt;
///         &lt;Setter.Value&gt;
///             &lt;ControlTemplate TargetType="{x:Type Window}"&gt;
///                 &lt;AdornerDecorator&gt;
///                     &lt;controls:ClientAreaBorder
///                         Background="{TemplateBinding Background}"
///                         BorderBrush="{TemplateBinding BorderBrush}"
///                         BorderThickness="{TemplateBinding BorderThickness}"&gt;
///                         &lt;ContentPresenter x:Name="ContentPresenter" /&gt;
///                     &lt;/controls:ClientAreaBorder&gt;
///                 &lt;/AdornerDecorator&gt;
///             &lt;/ControlTemplate&gt;
///         &lt;/Setter.Value&gt;
///     &lt;/Setter&gt;
/// &lt;/Style&gt;
/// </code>
/// </example>
public class ClientAreaBorder : System.Windows.Controls.Border, IThemeControl
{
    private Window? _window;

    public ApplicationTheme ApplicationTheme { get; set; } = ApplicationThemeManager.GetAppTheme();

    /// <summary>
    /// Gets the system value for the padded border thickness in WPF units.
    /// </summary>
    public Thickness PaddedBorderThickness => GetBorderThickness(includeResizeFrame: false);

    /// <summary>
    /// Gets the system resize frame dimensions in WPF units.
    /// </summary>
    public static Thickness ResizeFrameBorderThickness =>
        new(
            SystemParameters.ResizeFrameVerticalBorderWidth,
            SystemParameters.ResizeFrameHorizontalBorderHeight,
            SystemParameters.ResizeFrameVerticalBorderWidth,
            SystemParameters.ResizeFrameHorizontalBorderHeight
        );

    /// <summary>
    /// Gets the padding for a maximized window with a custom <see cref="WindowChrome"/>.
    /// </summary>
    public Thickness WindowChromeNonClientFrameThickness => GetBorderThickness(includeResizeFrame: true);

    public ClientAreaBorder()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <inheritdoc />
    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);

        // Use the correct padding for the first layout, before Loaded.
        if (Window.GetWindow(this) is { } window)
        {
            UpdatePadding(window);
        }
    }

    /// <inheritdoc />
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        if (_window is { WindowState: WindowState.Maximized })
        {
            UpdatePadding(_window);
        }
    }

    private Thickness GetBorderThickness(bool includeResizeFrame)
    {
        // The resize frame and the padding must both come from the same monitor's pixel grid.
        DpiScale scale = VisualTreeHelper.GetDpi(this);
        uint dpi = (uint)Math.Round(scale.PixelsPerInchX);
        int padding = GetMetric(SYSTEM_METRICS_INDEX.SM_CXPADDEDBORDER);
        int width = padding;
        int height = padding;
        if (includeResizeFrame)
        {
            width += GetMetric(SYSTEM_METRICS_INDEX.SM_CXSIZEFRAME);
            height += GetMetric(SYSTEM_METRICS_INDEX.SM_CYSIZEFRAME);
        }

        double x = width / scale.DpiScaleX;
        double y = height / scale.DpiScaleY;
        return new Thickness(x, y, x, y);

        int GetMetric(SYSTEM_METRICS_INDEX index) =>
            OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)
                ? PInvoke.GetSystemMetricsForDpi(index, dpi)
                : PInvoke.GetSystemMetrics(index);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not { } window)
        {
            return;
        }

        _window = window;
        window.StateChanged += OnWindowStateChanged;
        ApplicationThemeManager.Changed += OnThemeChanged;
        ApplicationTheme = ApplicationThemeManager.GetAppTheme();
        UpdatePadding(window);
        ApplyDefaultWindowBorder();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.StateChanged -= OnWindowStateChanged;
            _window = null;
            ApplicationThemeManager.Changed -= OnThemeChanged;
        }
    }

    private void OnThemeChanged(ApplicationTheme currentApplicationTheme, Color systemAccent)
    {
        ApplicationTheme = currentApplicationTheme;
        ApplyDefaultWindowBorder();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            UpdatePadding(window);
        }
    }

    private void UpdatePadding(Window window)
    {
        Thickness padding =
            window.WindowState == WindowState.Maximized ? WindowChromeNonClientFrameThickness : default;
        SetCurrentValue(PaddingProperty, padding);
    }

    private void ApplyDefaultWindowBorder()
    {
        if (Win32.Utilities.IsOSWindows11OrNewer || _window == null)
        {
            return;
        }

        Color borderColor =
            ApplicationTheme == ApplicationTheme.Light
                ? Color.FromArgb(0xFF, 0x7A, 0x7A, 0x7A)
                : Color.FromArgb(0xFF, 0x3A, 0x3A, 0x3A);
        _window.SetCurrentValue(
            System.Windows.Controls.Control.BorderBrushProperty,
            new SolidColorBrush(borderColor)
        );
        _window.SetCurrentValue(System.Windows.Controls.Control.BorderThicknessProperty, new Thickness(1));
    }
}
