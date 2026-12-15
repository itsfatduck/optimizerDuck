using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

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
        public int RapidScrollCount;
        public long LastFrame;
        public TimeSpan? RenderingTime;
        public double Smoothing;
    }

    private struct Axis
    {
        // WPF may apply offsets a layout later and round them to device pixels. Integrate
        // the unrounded position so even a subpixel step makes progress towards the target.
        private double _position;
        public double? Target { get; private set; }

        public bool Move(double offset, double limit, double delta)
        {
            if (Target is not { } target || (target - offset) * delta <= 0)
                _position = target = offset;

            var next = Math.Clamp(target + delta, 0, limit);
            if (next == offset && Target is null)
                return false;

            Target = next;
            return true;
        }

        public double? Advance(double offset, double limit, double fraction, double maxStep)
        {
            if (Target is not { } target)
                return null;

            target = Math.Min(target, limit);
            _position = Math.Min(_position, limit);
            var step = Math.Clamp((target - _position) * fraction, -maxStep, maxStep);
            var next = _position + step;
            if (Math.Abs(target - next) <= 0.5 || next == _position)
            {
                // Issue the final request once, even if the panel cannot represent it exactly.
                Target = null;
                return target == offset ? null : target;
            }

            Target = target;
            _position = next;
            return Math.Abs(next - offset) < 0.5 ? null : next;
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
            return;
        }

        element.PreviewMouseWheel -= OnPreviewMouseWheel;
        for (var i = Active.Count - 1; i >= 0; i--)
            if (Active[i].Owner == element)
                Stop(Active[i]);
    }

    private static bool UsesPixelOffsets(ScrollViewer viewer)
    {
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

        return content is not IScrollInfo
            || (
                content is VirtualizingStackPanel panel
                && ItemsControl.GetItemsOwner(panel) is { } owner
                && VirtualizingPanel.GetScrollUnit(owner) == ScrollUnit.Pixel
            );
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!GlobalEnabled || e.Handled || e.Delta == 0 || sender is not FrameworkElement owner)
            return;

        var viewer = owner as ScrollViewer ?? FindScrollViewer(owner);
        if (viewer is not { IsLoaded: true } || !UsesPixelOffsets(viewer))
            return;

        var horizontal = Keyboard.Modifiers == ModifierKeys.Shift;
        if (IsNestedScrollViewer(e.OriginalSource as DependencyObject, viewer, horizontal))
            return;

        e.Handled = TryScroll(owner, viewer, e.Delta, horizontal);
    }

    private static bool TryScroll(
        FrameworkElement owner,
        ScrollViewer viewer,
        int delta,
        bool horizontal
    )
    {
        var limit = horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
        if (limit <= 0)
            return false;

        var state = States.GetValue(viewer, static sv => new ScrollState(sv));
        var now = Stopwatch.GetTimestamp();
        var rapid =
            Stopwatch.GetElapsedTime(state.LastInput, now).TotalMilliseconds < 400
                ? state.RapidScrollCount + 1
                : 0;
        var distance = delta / -120.0 * GetScrollDelta(viewer);
        var multiplier = GetMultiplier(viewer);
        if (rapid >= 3 && multiplier > 1)
            distance *= multiplier;
        if (!double.IsFinite(distance) || distance == 0)
            return false;

        var moved = horizontal
            ? state.Horizontal.Move(viewer.HorizontalOffset, limit, distance)
            : state.Vertical.Move(viewer.VerticalOffset, limit, distance);
        if (!moved)
            return false;

        state.LastInput = now;
        state.RapidScrollCount = rapid;
        var smoothing = GetSmoothing(viewer);
        state.Smoothing = smoothing is > 0 and <= 1 ? smoothing : 0.2;
        if (state.Owner is not null)
            return true;

        state.Owner = owner;
        state.LastFrame = now;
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
            if (!viewer.IsLoaded || !UsesPixelOffsets(viewer))
            {
                Stop(state);
                continue;
            }
            if (state.RenderingTime == time)
                continue;

            // Preserve the old easing and speed cap at 60 Hz, independent of callback rate.
            var frames = Stopwatch.GetElapsedTime(state.LastFrame, now).TotalSeconds * 60;
            if (frames <= 0)
                continue;
            state.LastFrame = now;
            state.RenderingTime = time;
            var fraction = 1 - Math.Pow(1 - state.Smoothing, frames);
            var maxStep = 80 * frames;
            var y = state.Vertical.Advance(
                viewer.VerticalOffset,
                viewer.ScrollableHeight,
                fraction,
                maxStep
            );
            var x = state.Horizontal.Advance(
                viewer.HorizontalOffset,
                viewer.ScrollableWidth,
                fraction,
                maxStep
            );
            if (y.HasValue)
                viewer.ScrollToVerticalOffset(y.Value);
            if (x.HasValue)
                viewer.ScrollToHorizontalOffset(x.Value);

            if (state.Vertical.Target is null && state.Horizontal.Target is null)
                Stop(state, interrupted: false);
        }
    }

    private static bool IsNestedScrollViewer(
        DependencyObject? element,
        ScrollViewer parent,
        bool horizontal
    )
    {
        while (element is not null && element != parent)
        {
            if (
                element is ScrollViewer inner
                && (horizontal ? inner.ScrollableWidth : inner.ScrollableHeight) > 0
            )
                return true;
            element = GetParent(element);
        }
        return false;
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
