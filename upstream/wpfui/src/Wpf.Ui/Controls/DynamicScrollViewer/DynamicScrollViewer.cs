// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Controls;
using System.Windows.Threading;

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

/// <summary>
/// Custom <see cref="System.Windows.Controls.ScrollViewer"/> with events depending on actions taken by the user.
/// </summary>
[DefaultEvent("ScrollChangedEvent")]
public class DynamicScrollViewer : PassiveScrollViewer
{
    /// <summary>Identifies the <see cref="IsScrollingVertically"/> dependency property.</summary>
    public static readonly DependencyProperty IsScrollingVerticallyProperty = DependencyProperty.Register(
        nameof(IsScrollingVertically),
        typeof(bool),
        typeof(DynamicScrollViewer),
        new PropertyMetadata(false)
    );

    /// <summary>Identifies the <see cref="IsScrollingHorizontally"/> dependency property.</summary>
    public static readonly DependencyProperty IsScrollingHorizontallyProperty = DependencyProperty.Register(
        nameof(IsScrollingHorizontally),
        typeof(bool),
        typeof(DynamicScrollViewer),
        new PropertyMetadata(false)
    );

    /// <summary>Identifies the <see cref="MinimalChange"/> dependency property.</summary>
    public static readonly DependencyProperty MinimalChangeProperty = DependencyProperty.Register(
        nameof(MinimalChange),
        typeof(double),
        typeof(DynamicScrollViewer),
        new PropertyMetadata(40d)
    );

    /// <summary>Identifies the <see cref="Timeout"/> dependency property.</summary>
    public static readonly DependencyProperty TimeoutProperty = DependencyProperty.Register(
        nameof(Timeout),
        typeof(int),
        typeof(DynamicScrollViewer),
        new PropertyMetadata(1200, OnTimeoutChanged)
    );

    private ScrollAxis? _horizontal;
    private ScrollAxis? _vertical;

    public DynamicScrollViewer()
    {
        Unloaded += (_, _) =>
        {
            _horizontal?.Reset();
            _vertical?.Reset();
        };
    }

    /// <summary>
    /// Gets or sets a value indicating whether the user was scrolling vertically for the last few seconds.
    /// </summary>
    public bool IsScrollingVertically
    {
        get => (bool)GetValue(IsScrollingVerticallyProperty);
        set => SetValue(IsScrollingVerticallyProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the user was scrolling horizontally for the last few seconds.
    /// </summary>
    public bool IsScrollingHorizontally
    {
        get => (bool)GetValue(IsScrollingHorizontallyProperty);
        set => SetValue(IsScrollingHorizontallyProperty, value);
    }

    /// <summary>
    /// Gets or sets the value required for the scroll to show automatically.
    /// </summary>
    public double MinimalChange
    {
        get => (double)GetValue(MinimalChangeProperty);
        set => SetValue(MinimalChangeProperty, value);
    }

    /// <summary>
    /// Gets or sets how long scrolling stays active after the last movement, in milliseconds.
    /// The default is 1200. Nonpositive values disable the delay. Values of 10000 or more
    /// use the original 1000 ms fallback.
    /// </summary>
    public int Timeout
    {
        get => (int)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    /// <summary>
    /// OnScrollChanged is an override called whenever scrolling state changes on this <see cref="DynamicScrollViewer"/>.
    /// </summary>
    /// <remarks>
    /// OnScrollChanged fires the ScrollChangedEvent. Overriders of this method should call
    /// base.OnScrollChanged(args) if they want the event to be fired.
    /// </remarks>
    /// <param name="e">ScrollChangedEventArgs containing information about the change in scrolling state.</param>
    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);

        double minimum = MinimalChange;
        if (Math.Abs(e.HorizontalChange) > minimum)
        {
            _horizontal ??= new ScrollAxis(this, IsScrollingHorizontallyProperty);
            _horizontal.Scroll();
        }

        if (Math.Abs(e.VerticalChange) > minimum)
        {
            _vertical ??= new ScrollAxis(this, IsScrollingVerticallyProperty);
            _vertical.Scroll();
        }
    }

    private static void OnTimeoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        DynamicScrollViewer viewer = (DynamicScrollViewer)d;
        viewer._horizontal?.UpdateTimeout();
        viewer._vertical?.UpdateTimeout();
    }

    private sealed class ScrollAxis
    {
        private readonly DynamicScrollViewer _viewer;
        private readonly DependencyProperty _property;
        private readonly DispatcherTimer _timer;
        private long _lastScroll;

        internal ScrollAxis(DynamicScrollViewer viewer, DependencyProperty property)
        {
            _viewer = viewer;
            _property = property;
            _timer = new DispatcherTimer(DispatcherPriority.Background, viewer.Dispatcher);
            _timer.Tick += (_, _) => UpdateTimeout();
        }

        private int Delay
        {
            get
            {
                int timeout = _viewer.Timeout;
                return timeout >= 10_000 ? 1_000 : timeout;
            }
        }

        internal void Scroll()
        {
            // Keep one dispatcher operation pending during a burst. The tick checks the latest movement.
            _lastScroll = Environment.TickCount64;
            if (!_timer.IsEnabled)
            {
                int delay = Delay;
                if (delay <= 0 || !_viewer.IsLoaded)
                {
                    return;
                }

                _timer.Interval = TimeSpan.FromMilliseconds(delay);
                _timer.Start();
            }

            if (!(bool)_viewer.GetValue(_property))
            {
                _viewer.SetCurrentValue(_property, true);
            }
        }

        internal void UpdateTimeout()
        {
            if (!_timer.IsEnabled)
            {
                return;
            }

            long remaining = Delay - (Environment.TickCount64 - _lastScroll);
            if (remaining > 0)
            {
                _timer.Interval = TimeSpan.FromMilliseconds(remaining);
                return;
            }

            Reset();
        }

        internal void Reset()
        {
            if (_timer.IsEnabled)
            {
                _timer.Stop();
                _viewer.SetCurrentValue(_property, false);
            }
        }
    }
}
