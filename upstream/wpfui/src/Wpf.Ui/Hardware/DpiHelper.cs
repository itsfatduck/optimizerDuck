// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using Windows.Win32;
using Windows.Win32.Foundation;

namespace Wpf.Ui.Hardware;

/// <summary>
/// Provides access to various DPI-related methods.
/// </summary>
internal static class DpiHelper
{
    [ThreadStatic]
    private static Matrix _transformToDevice;

    [ThreadStatic]
    private static Matrix _transformToDip;

    /// <summary>
    /// Default DPI value.
    /// </summary>
    internal const int DefaultDpi = 96;

    /// <summary>
    /// Gets DPI of the selected <see cref="Window"/>.
    /// </summary>
    /// <param name="window">The window that you want to get information about.</param>
    public static DisplayDpi GetWindowDpi(Window? window)
    {
        if (window is null)
        {
            return new DisplayDpi(DefaultDpi, DefaultDpi);
        }

        return GetWindowDpi(new WindowInteropHelper(window).Handle);
    }

    /// <summary>
    /// Gets the DPI for a native window, falling back to 96 DPI for missing or invalid handles.
    /// </summary>
    public static DisplayDpi GetWindowDpi(IntPtr windowHandle)
    {
        if (windowHandle != IntPtr.Zero && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
        {
            int dpi = (int)PInvoke.GetDpiForWindow(new HWND(windowHandle));
            if (dpi > 0)
            {
                return new DisplayDpi(dpi, dpi);
            }
        }

        return new DisplayDpi(DefaultDpi, DefaultDpi);
    }

    /// <summary>
    /// Convert a point in device independent pixels (1/96") to a point in the system coordinates.
    /// </summary>
    /// <param name="logicalPoint">A point in the logical coordinate system.</param>
    /// <param name="dpiScaleX">Horizontal DPI scale.</param>
    /// <param name="dpiScaleY">Vertical DPI scale.</param>
    /// <returns>Returns the parameter converted to the system's coordinates.</returns>
    public static Point LogicalPixelsToDevice(Point logicalPoint, double dpiScaleX, double dpiScaleY)
    {
        _transformToDevice = Matrix.Identity;
        _transformToDevice.Scale(dpiScaleX, dpiScaleY);

        return _transformToDevice.Transform(logicalPoint);
    }

    /// <summary>
    /// Convert a point in system coordinates to a point in device independent pixels (1/96").
    /// </summary>
    /// <returns>Returns the parameter converted to the device independent coordinate system.</returns>
    public static Point DevicePixelsToLogical(Point devicePoint, double dpiScaleX, double dpiScaleY)
    {
        _transformToDip = Matrix.Identity;
        _transformToDip.Scale(1d / dpiScaleX, 1d / dpiScaleY);

        return _transformToDip.Transform(devicePoint);
    }

    public static Rect LogicalRectToDevice(Rect logicalRectangle, double dpiScaleX, double dpiScaleY)
    {
        Point topLeft = LogicalPixelsToDevice(
            new Point(logicalRectangle.Left, logicalRectangle.Top),
            dpiScaleX,
            dpiScaleY
        );
        Point bottomRight = LogicalPixelsToDevice(
            new Point(logicalRectangle.Right, logicalRectangle.Bottom),
            dpiScaleX,
            dpiScaleY
        );

        return new Rect(topLeft, bottomRight);
    }

    public static Rect DeviceRectToLogical(Rect deviceRectangle, double dpiScaleX, double dpiScaleY)
    {
        Point topLeft = DevicePixelsToLogical(
            new Point(deviceRectangle.Left, deviceRectangle.Top),
            dpiScaleX,
            dpiScaleY
        );
        Point bottomRight = DevicePixelsToLogical(
            new Point(deviceRectangle.Right, deviceRectangle.Bottom),
            dpiScaleX,
            dpiScaleY
        );

        return new Rect(topLeft, bottomRight);
    }

    public static Size LogicalSizeToDevice(Size logicalSize, double dpiScaleX, double dpiScaleY)
    {
        Point pt = LogicalPixelsToDevice(
            new Point(logicalSize.Width, logicalSize.Height),
            dpiScaleX,
            dpiScaleY
        );

        return new Size { Width = pt.X, Height = pt.Y };
    }

    public static Size DeviceSizeToLogical(Size deviceSize, double dpiScaleX, double dpiScaleY)
    {
        Point pt = DevicePixelsToLogical(
            new Point(deviceSize.Width, deviceSize.Height),
            dpiScaleX,
            dpiScaleY
        );

        return new Size(pt.X, pt.Y);
    }

    public static Thickness LogicalThicknessToDevice(
        Thickness logicalThickness,
        double dpiScaleX,
        double dpiScaleY
    )
    {
        Point topLeft = LogicalPixelsToDevice(
            new Point(logicalThickness.Left, logicalThickness.Top),
            dpiScaleX,
            dpiScaleY
        );
        Point bottomRight = LogicalPixelsToDevice(
            new Point(logicalThickness.Right, logicalThickness.Bottom),
            dpiScaleX,
            dpiScaleY
        );

        return new Thickness(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }
}
