using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.Behaviors;

public static class SmoothScrollBehavior
{
    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();
    private static readonly List<ScrollState> Active = [];

    /// <summary>Enables smooth wheel input without changing the viewer's scroll provider.</summary>
    public static bool GlobalEnabled
    {
        get;
        set
        {
            field = value;
            if (!value)
            {
                while (Active.Count > 0)
                    Stop(Active[^1]);
            }
        }
    } = true;

    private sealed class ScrollState(ScrollViewer viewer)
    {
        public ScrollViewer Viewer { get; } = viewer;
        public FrameworkElement? Owner;
        public Axis Horizontal;
        public Axis Vertical;
        public long LastInput;
        public bool LastHorizontal;
        public double Burst;
        public TimeSpan? RenderingTime;
        public double Smoothing;

        private INotifyCollectionChanged? _rows;
        private Size? _viewport;
        private double _lastExtent;
        private double _endLimit;

        public bool IsTrackingEnd { get; private set; }

        public void TrackRows(ItemsControl? items, bool toEnd = false)
        {
            var collection = items?.Items;
            IsTrackingEnd = toEnd && collection is not null;
            if (ReferenceEquals(collection, _rows))
                return;

            if (_rows is not null)
                _rows.CollectionChanged -= OnRowsChanged;

            _rows = collection;
            if (_rows is not null)
                _rows.CollectionChanged += OnRowsChanged;
        }

        private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            _viewport = null;
            IsTrackingEnd = false;
        }

        public bool IsDone =>
            Horizontal.Target is null && Vertical.Target is null && !IsTrackingEnd;

        public void ObserveOffsets(ItemsControl? items)
        {
            Horizontal.CancelIfRedirected(Viewer.HorizontalOffset, Viewer.ScrollableWidth);
            if (_rows is not null && !ReferenceEquals(_rows, items?.Items))
                TrackRows(null);

            var viewport = new Size(Viewer.ViewportWidth, Viewer.ViewportHeight);
            var sameLayout = _rows is not null && viewport == _viewport;
            var extent = Viewer.ExtentHeight;

            // Measuring newly visible rows can move the anchor without a scroll command.
            var anchorShift = sameLayout ? extent - _lastExtent : 0;
            var offset = Viewer.VerticalOffset;
            var redirected = Vertical.CancelIfRedirected(
                offset,
                Viewer.ScrollableHeight,
                anchorShift
            );
            _viewport = viewport;
            _lastExtent = extent;

            // Once the last step was sent, follow only a bottom we actually reached.
            if (!sameLayout || redirected || (Vertical.Target is null && offset < _endLimit - 0.5))
                IsTrackingEnd = false;
        }

        public double? AdvanceVertical(long now)
        {
            var offset = Viewer.VerticalOffset;
            var limit = Viewer.ScrollableHeight;
            if (!IsTrackingEnd)
                return Vertical.Advance(offset, limit, now, Smoothing);

            if (Vertical.Target.HasValue)
            {
                _endLimit = limit;
                return Vertical.Advance(offset, limit, now, Smoothing, atEnd: true);
            }

            // One last measurement may push the bottom down.
            TrackRows(null);
            return limit > _endLimit && offset < limit ? limit : null;
        }
    }

    private struct Axis
    {
        // WPF may apply offsets a layout later and round them to device pixels. Integrate
        // the unrounded position so even a subpixel step makes progress towards the target.
        private double _position;
        private double _lastOffset;
        private double _requestedOffset;
        private long _lastUpdate;
        public double? Target { get; private set; }

        public bool CancelIfRedirected(double offset, double limit, double anchorShift = 0)
        {
            var lower = Math.Min(_lastOffset, _requestedOffset) + Math.Min(anchorShift, 0);
            var upper = Math.Max(_lastOffset, _requestedOffset) + Math.Max(anchorShift, 0);
            var redirected =
                Target.HasValue && (offset < Math.Min(lower, limit) - 0.5 || offset > upper + 0.5);
            if (redirected)
                Target = null;

            _lastOffset = offset;
            _requestedOffset = Target.HasValue ? Math.Min(_requestedOffset, limit) : offset;
            return redirected;
        }

        public bool Move(double offset, double limit, double delta, long now, double smoothing)
        {
            if (Target is not { } target || (target - offset) * delta <= 0)
            {
                _position = target = offset;
                _lastUpdate = now;
            }
            else
            {
                // Time spent waiting for input belongs to the previous target.
                target = Math.Min(target, limit);
                Integrate(target, limit, now, smoothing);
            }

            var next = Math.Clamp(target + delta, 0, limit);
            if (next == offset && (Target is null || Target == offset))
                return false;

            Target = next;
            return true;
        }

        public double? Advance(
            double offset,
            double limit,
            long now,
            double smoothing,
            bool atEnd = false
        )
        {
            if (Target is not { } target || now <= _lastUpdate)
                return null;

            // Virtualizing panels revise their extent as they measure rows of different heights.
            target = atEnd ? limit : Math.Min(target, limit);
            var previous = _position;
            Integrate(target, limit, now, smoothing);
            if (Math.Abs(target - _position) <= 0.5 || _position == previous)
            {
                // Issue the final request once, even if the panel cannot represent it exactly.
                Target = null;
                return target == offset ? null : target;
            }

            Target = target;
            if (Math.Abs(_position - offset) < 0.5)
                return null;

            _requestedOffset = _position;
            return _position;
        }

        private void Integrate(double target, double limit, long now, double smoothing)
        {
            var frames = Stopwatch.GetElapsedTime(_lastUpdate, now).TotalSeconds * 60;
            _lastUpdate = now;
            _position = Math.Min(_position, limit);
            var fraction = 1 - Math.Pow(1 - smoothing, frames);
            var maxStep = 80 * frames;
            _position += Math.Clamp((target - _position) * fraction, -maxStep, maxStep);
        }
    }

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged)
        );

    public static readonly DependencyProperty ScrollDeltaProperty =
        DependencyProperty.RegisterAttached(
            "ScrollDelta",
            typeof(double),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(48.0)
        );

    public static readonly DependencyProperty MultiplierProperty =
        DependencyProperty.RegisterAttached(
            "Multiplier",
            typeof(double),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(1.0)
        );

    public static readonly DependencyProperty SmoothingProperty =
        DependencyProperty.RegisterAttached(
            "Smoothing",
            typeof(double),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(0.20)
        );

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) =>
        obj.SetValue(IsEnabledProperty, value);

    public static double GetScrollDelta(DependencyObject obj) =>
        (double)obj.GetValue(ScrollDeltaProperty);

    public static void SetScrollDelta(DependencyObject obj, double value) =>
        obj.SetValue(ScrollDeltaProperty, value);

    public static double GetMultiplier(DependencyObject obj) =>
        (double)obj.GetValue(MultiplierProperty);

    public static void SetMultiplier(DependencyObject obj, double value) =>
        obj.SetValue(MultiplierProperty, value);

    public static double GetSmoothing(DependencyObject obj) =>
        (double)obj.GetValue(SmoothingProperty);

    public static void SetSmoothing(DependencyObject obj, double value) =>
        obj.SetValue(SmoothingProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        if ((bool)e.NewValue)
        {
            element.PreviewMouseWheel += OnPreviewMouseWheel;
            if (element is PassiveScrollViewer)
                element.MouseWheel += OnSpilledWheel;
            return;
        }

        element.PreviewMouseWheel -= OnPreviewMouseWheel;
        if (element is PassiveScrollViewer)
            element.MouseWheel -= OnSpilledWheel;
        for (var i = Active.Count - 1; i >= 0; i--)
            if (Active[i].Owner == element)
                Stop(Active[i]);
    }

    private static bool UsesPixelOffsets(ScrollViewer viewer, out ItemsControl? items)
    {
        items = null;
        if (!viewer.CanContentScroll)
            return true;

        // CanContentScroll delegates to IScrollInfo only when a provider exists. A
        // UniformGrid, for example, still scrolls through the ScrollContentPresenter.
        var content = viewer.Content;
        if (content is ItemsPresenter presenter)
        {
            if (VisualTreeHelper.GetChildrenCount(presenter) == 0)
                return false;
            content = VisualTreeHelper.GetChild(presenter, 0);
        }

        if (content is not IScrollInfo)
            return true;
        if (
            content is not VirtualizingStackPanel panel
            || ItemsControl.GetItemsOwner(panel) is not { } owner
            || VirtualizingPanel.GetScrollUnit(owner) != ScrollUnit.Pixel
        )
            return false;

        if (panel.Orientation == Orientation.Vertical)
            items = owner;
        return true;
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!GlobalEnabled || e.Handled || e.Delta == 0 || sender is not FrameworkElement owner)
            return;

        var viewer = owner as ScrollViewer ?? FindScrollViewer(owner);
        if (viewer is not { IsLoaded: true } || !UsesPixelOffsets(viewer, out var items))
            return;

        var horizontal = Keyboard.Modifiers == ModifierKeys.Shift;
        if (!OwnsWheel(e.OriginalSource as DependencyObject, viewer, horizontal))
            return;

        e.Handled = TryScroll(owner, viewer, e.Delta, horizontal, items);
    }

    // The passive viewer leaves an outward notch unhandled at its edge. Its parent
    // already skipped preview and would otherwise apply the whole step at once.
    private static void OnSpilledWheel(object sender, MouseWheelEventArgs e)
    {
        if (
            !GlobalEnabled
            || e.Delta == 0
            || Keyboard.Modifiers == ModifierKeys.Shift
            || sender is not PassiveScrollViewer { IsScrollSpillEnabled: true } child
        )
            return;

        for (var current = GetParent(child); current is not null; current = GetParent(current))
        {
            if (current is not ScrollViewer parent)
                continue;
            if (parent.IsLoaded && GetIsEnabled(parent) && UsesPixelOffsets(parent, out var items))
                e.Handled = TryScroll(parent, parent, e.Delta, false, items);
            return;
        }
    }

    private static bool TryScroll(
        FrameworkElement owner,
        ScrollViewer viewer,
        int delta,
        bool horizontal,
        ItemsControl? items
    )
    {
        var limit = horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
        if (limit <= 0)
            return false;

        var state = States.GetValue(viewer, static sv => new ScrollState(sv));
        var now = Stopwatch.GetTimestamp();

        // Only the part beyond three notches is accelerated, even for a combined wheel message.
        var notches = -(double)delta / Mouse.MouseWheelDeltaForOneLine;
        var previous =
            state.LastHorizontal == horizontal
            && Math.Sign(state.Burst) == Math.Sign(notches)
            && Stopwatch.GetElapsedTime(state.LastInput, now).TotalMilliseconds < 400
                ? state.Burst
                : 0;
        var burst = Math.Clamp(previous + notches, -3, 3);
        var extra = previous + notches - burst;
        var multiplier = GetMultiplier(viewer);
        if (extra != 0 && multiplier > 1)
            notches += extra * (multiplier - 1);

        var distance = notches * GetScrollDelta(viewer);
        if (!double.IsFinite(distance) || distance == 0)
            return false;

        state.ObserveOffsets(items);
        var moved = horizontal
            ? state.Horizontal.Move(viewer.HorizontalOffset, limit, distance, now, state.Smoothing)
            : state.Vertical.Move(viewer.VerticalOffset, limit, distance, now, state.Smoothing);
        if (!moved)
            return false;

        if (!horizontal)
        {
            var toEnd = distance > 0 && (state.Vertical.Target == limit || state.IsTrackingEnd);
            state.TrackRows(items, toEnd);
        }

        state.LastInput = now;
        state.LastHorizontal = horizontal;
        state.Burst = burst;
        var smoothing = GetSmoothing(viewer);
        state.Smoothing = smoothing is > 0 and <= 1 ? smoothing : 0.2;
        if (state.Owner is not null)
            return true;

        state.Owner = owner;
        viewer.Unloaded += OnInterrupted;
        viewer.PreviewMouseDown += OnInterrupted;
        viewer.PreviewKeyDown += OnPreviewKeyDown;
        Active.Add(state);
        if (Active.Count == 1)
            CompositionTarget.Rendering += OnRendering;
        return true;
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (
            e.Key
            is Key.Home
                or Key.End
                or Key.PageUp
                or Key.PageDown
                or Key.Up
                or Key.Down
                or Key.Left
                or Key.Right
        )
            OnInterrupted(sender, e);
    }

    private static void OnInterrupted(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer viewer && States.TryGetValue(viewer, out var state))
            Stop(state);
    }

    private static void Stop(ScrollState state, bool interrupted = true)
    {
        var viewer = state.Viewer;
        viewer.Unloaded -= OnInterrupted;
        viewer.PreviewMouseDown -= OnInterrupted;
        viewer.PreviewKeyDown -= OnPreviewKeyDown;
        state.TrackRows(null);
        state.Owner = null;
        state.Horizontal = default;
        state.Vertical = default;
        state.RenderingTime = null;
        if (interrupted)
            States.Remove(viewer);
        Active.Remove(state);
        if (Active.Count == 0)
            CompositionTarget.Rendering -= OnRendering;
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        var now = Stopwatch.GetTimestamp();
        for (var i = Active.Count - 1; i >= 0; i--)
        {
            var state = Active[i];
            var viewer = state.Viewer;
            if (!viewer.IsLoaded || !viewer.IsVisible || !UsesPixelOffsets(viewer, out var items))
            {
                Stop(state);
                continue;
            }

            // ScrollViewer invalidates arrange when queuing an offset. Read it after layout.
            if (!viewer.IsArrangeValid || state.RenderingTime == time)
                continue;

            state.RenderingTime = time;
            state.ObserveOffsets(items);
            var y = state.AdvanceVertical(now);
            var x = state.Horizontal.Advance(
                viewer.HorizontalOffset,
                viewer.ScrollableWidth,
                now,
                state.Smoothing
            );
            if (y.HasValue)
                viewer.ScrollToVerticalOffset(y.Value);
            if (x.HasValue)
                viewer.ScrollToHorizontalOffset(x.Value);

            if (state.IsDone)
                Stop(state, interrupted: false);
        }
    }

    private static bool OwnsWheel(DependencyObject? element, ScrollViewer parent, bool horizontal)
    {
        while (element is not null && element != parent)
        {
            if (
                element is ScrollViewer inner
                && (horizontal ? inner.ScrollableWidth : inner.ScrollableHeight) > 0
            )
                return false;
            element = GetParent(element);
        }

        // A popup can route input to the page without sharing its visual tree.
        return element == parent;
    }

    // e.OriginalSource can be a ContentElement (Run, Span), which VisualTreeHelper.GetParent rejects.
    private static DependencyObject? GetParent(DependencyObject element) =>
        element switch
        {
            Visual or Visual3D => VisualTreeHelper.GetParent(element),
            ContentElement ce => ContentOperations.GetParent(ce)
                ?? (ce as FrameworkContentElement)?.Parent,
            _ => null,
        };

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer viewer)
            return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(element, i)) is { } inner)
                return inner;
        return null;
    }
}
