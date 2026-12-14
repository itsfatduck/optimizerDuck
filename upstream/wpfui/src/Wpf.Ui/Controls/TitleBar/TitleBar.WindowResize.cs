// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Edge = System.Windows.Shell.NonClientFrameEdges;

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

/// <summary>
/// Provides optional window-resize related hit-testing support for the <see cref="TitleBar"/> control.
/// </summary>
public partial class TitleBar
{
    private (int X, int Y)? _borderPixels;

    private IntPtr GetWindowBorderHitTestResult(IntPtr hwnd, IntPtr lParam)
    {
        if (_currentWindow is not { } window || !PInvoke.GetWindowRect(new HWND(hwnd), out RECT windowRect))
        {
            return (IntPtr)PInvoke.HTNOWHERE;
        }

        (int borderX, int borderY) = _borderPixels ??= GetBorderPixels(window);
        long position = lParam.ToInt64();
        int x = unchecked((short)position);
        int y = unchecked((short)(position >> 16));

        Edge hit = Edge.None;
        if (x < windowRect.left + borderX)
        {
            hit |= Edge.Left;
        }

        if (x >= windowRect.right - borderX)
        {
            hit |= Edge.Right;
        }

        if (y < windowRect.top + borderY)
        {
            hit |= Edge.Top;
        }

        if (y >= windowRect.bottom - borderY)
        {
            hit |= Edge.Bottom;
        }

        return hit switch
        {
            Edge.Top | Edge.Left => (IntPtr)PInvoke.HTTOPLEFT,
            Edge.Top | Edge.Right => (IntPtr)PInvoke.HTTOPRIGHT,
            Edge.Bottom | Edge.Left => (IntPtr)PInvoke.HTBOTTOMLEFT,
            Edge.Bottom | Edge.Right => (IntPtr)PInvoke.HTBOTTOMRIGHT,
            Edge.Top => (IntPtr)PInvoke.HTTOP,
            Edge.Left => (IntPtr)PInvoke.HTLEFT,
            Edge.Bottom => (IntPtr)PInvoke.HTBOTTOM,
            Edge.Right => (IntPtr)PInvoke.HTRIGHT,
            _ => (IntPtr)PInvoke.HTNOWHERE,
        };
    }

    private static (int X, int Y) GetBorderPixels(Window window)
    {
        // WindowChrome and SystemParameters use DIPs. WM_NCHITTEST uses screen pixels.
        Thickness border =
            WindowChrome.GetWindowChrome(window)?.ResizeBorderThickness
            ?? SystemParameters.WindowResizeBorderThickness;
        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        double width = Math.Max(border.Left, border.Right) * dpi.DpiScaleX;
        double height = Math.Max(border.Top, border.Bottom) * dpi.DpiScaleY;

        return (Math.Max(2, (int)Math.Ceiling(width)), Math.Max(2, (int)Math.Ceiling(height)));
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        _borderPixels = null;
    }
}
