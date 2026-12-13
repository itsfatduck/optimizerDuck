// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Wpf.Ui.Controls;

public class EffectThicknessDecorator : Decorator
{
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness),
        typeof(Thickness),
        typeof(EffectThicknessDecorator),
        new PropertyMetadata(new Thickness(35), OnThicknessChanged)
    );

    public static readonly DependencyProperty AnimationDelayProperty = DependencyProperty.Register(
        nameof(AnimationDelay),
        typeof(TimeSpan),
        typeof(EffectThicknessDecorator),
        new PropertyMetadata(TimeSpan.Zero)
    );

    public static readonly DependencyProperty AnimationElementProperty = DependencyProperty.Register(
        nameof(AnimationElement),
        typeof(UIElement),
        typeof(EffectThicknessDecorator),
        new PropertyMetadata(null, OnAnimationElementChanged)
    );

    private FrameworkElement? _host;
    private DispatcherTimer? _delay;
    private (UIElement Element, Effect Effect)? _pendingEffect;

    public EffectThicknessDecorator()
    {
        Loaded += (_, _) => AttachHost();
        Unloaded += (_, _) => DetachHost();
        SizeChanged += (_, _) => UpdateLayout();
    }

    public TimeSpan AnimationDelay
    {
        get { return (TimeSpan)GetValue(AnimationDelayProperty); }
        set { SetValue(AnimationDelayProperty, value); }
    }

    public UIElement? AnimationElement
    {
        get { return (UIElement?)GetValue(AnimationElementProperty); }
        set { SetValue(AnimationElementProperty, value); }
    }

    /// <summary>
    /// Gets or sets the thickness of the effect around the containing element.
    /// </summary>
    public Thickness Thickness
    {
        get { return (Thickness)GetValue(ThicknessProperty); }
        set { SetValue(ThicknessProperty, value); }
    }

    /// <inheritdoc />
    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);

        if (VisualParent is null)
        {
            DetachHost();
        }
        else if (IsLoaded)
        {
            AttachHost();
        }
        else if (IsInitialized)
        {
            ApplyMargin(FindHost());
        }
    }

    /// <inheritdoc />
    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);

        // Reserve room for the shadow before the first measure, even for an unopened popup.
        ApplyMargin(FindHost());
    }

    private FrameworkElement? FindHost()
    {
        FrameworkElement? element = this;
        while (element is not null)
        {
            if (element is Popup or System.Windows.Controls.ToolTip or System.Windows.Controls.ContextMenu)
            {
                return element;
            }

            element = element.Parent as FrameworkElement
                ?? VisualTreeHelper.GetParent(element) as FrameworkElement;
        }

        return null;
    }

    private void AttachHost()
    {
        FrameworkElement? host = FindHost();
        if (_host == host)
        {
            return;
        }

        DetachHost();
        _host = host;
        ApplyMargin(host);

        switch (host)
        {
            case Popup popup:
                popup.Opened += OnHostOpened;
                popup.Closed += OnHostClosed;
                break;
            case ToolTip toolTip:
                toolTip.Opened += OnHostOpened;
                toolTip.Closed += OnHostClosed;
                break;
            case ContextMenu menu:
                menu.Opened += OnHostOpened;
                menu.Closed += OnHostClosed;
                break;
        }

        // Popup.Opened may precede the child's Loaded event.
        if (host is Popup { IsOpen: true } or ToolTip { IsOpen: true } or ContextMenu { IsOpen: true })
        {
            DelayEffect();
        }
    }

    private void DetachHost()
    {
        switch (_host)
        {
            case Popup popup:
                popup.Opened -= OnHostOpened;
                popup.Closed -= OnHostClosed;
                break;
            case ToolTip toolTip:
                toolTip.Opened -= OnHostOpened;
                toolTip.Closed -= OnHostClosed;
                break;
            case ContextMenu menu:
                menu.Opened -= OnHostOpened;
                menu.Closed -= OnHostClosed;
                break;
        }

        _host = null;
        RestoreEffect();
    }

    private void OnHostOpened(object? sender, EventArgs args) => DelayEffect();

    private void OnHostClosed(object? sender, EventArgs args) => RestoreEffect();

    private void DelayEffect()
    {
        if (AnimationDelay <= TimeSpan.Zero || AnimationElement is not { Effect: { } effect } element)
        {
            return;
        }

        if (_delay is null)
        {
            _delay = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
            _delay.Tick += (_, _) => RestoreEffect();
        }

        _pendingEffect = (element, effect);
        _delay.Interval = AnimationDelay;
        _delay.Start();
        element.SetCurrentValue(EffectProperty, null);
    }

    private void RestoreEffect()
    {
        _delay?.Stop();
        if (_pendingEffect is { } pending)
        {
            _pendingEffect = null;
            if (pending.Element.Effect is null)
            {
                pending.Element.SetCurrentValue(EffectProperty, pending.Effect);
            }
        }
    }

    private static void OnAnimationElementChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((EffectThicknessDecorator)d).RestoreEffect();

    private static void OnThicknessChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        EffectThicknessDecorator decorator = (EffectThicknessDecorator)d;
        decorator.ApplyMargin(decorator.FindHost());
    }

    private void ApplyMargin(FrameworkElement? host)
    {
        FrameworkElement? target = host is Popup popup ? popup.Child as FrameworkElement : host;
        target?.SetCurrentValue(MarginProperty, Thickness);
    }
}
