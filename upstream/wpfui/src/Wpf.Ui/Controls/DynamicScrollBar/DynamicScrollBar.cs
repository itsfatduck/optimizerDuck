// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Windows.Input;
using System.Windows.Threading;

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

/// <summary>
/// Custom <see cref="System.Windows.Controls.Primitives.ScrollBar"/> with events depending on actions taken by the user.
/// </summary>
public class DynamicScrollBar : System.Windows.Controls.Primitives.ScrollBar
{
    /// <summary>Identifies the <see cref="IsScrolling"/> dependency property.</summary>
    public static readonly DependencyProperty IsScrollingProperty = DependencyProperty.Register(
        nameof(IsScrolling),
        typeof(bool),
        typeof(DynamicScrollBar),
        new PropertyMetadata(false, OnInteractionChanged)
    );

    /// <summary>Identifies the <see cref="IsInteracted"/> dependency property.</summary>
    public static readonly DependencyProperty IsInteractedProperty = DependencyProperty.Register(
        nameof(IsInteracted),
        typeof(bool),
        typeof(DynamicScrollBar),
        new PropertyMetadata(false, OnInteractionChanged)
    );

    /// <summary>Identifies the <see cref="Timeout"/> dependency property.</summary>
    public static readonly DependencyProperty TimeoutProperty = DependencyProperty.Register(
        nameof(Timeout),
        typeof(int),
        typeof(DynamicScrollBar),
        new PropertyMetadata(1000, OnInteractionChanged)
    );

    private DispatcherTimer? _hideTimer;

    public DynamicScrollBar()
    {
        Loaded += (_, _) => UpdateInteraction();
        Unloaded += (_, _) => EndInteraction();
    }

    /// <summary>
    /// Gets or sets a value indicating whether the user was recently scrolling in the last few seconds.
    /// </summary>
    public bool IsScrolling
    {
        get => (bool)GetValue(IsScrollingProperty);
        set => SetValue(IsScrollingProperty, value);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the user has taken an action related to scrolling.
    /// </summary>
    public bool IsInteracted
    {
        get => (bool)GetValue(IsInteractedProperty);
        set => SetValue(IsInteractedProperty, value);
    }

    /// <summary>
    /// Gets or sets the additional delay in milliseconds before hiding the scrollbar.
    /// Nonpositive values hide it as soon as scrolling and hovering stop.
    /// </summary>
    public int Timeout
    {
        get => (int)GetValue(TimeoutProperty);
        set => SetValue(TimeoutProperty, value);
    }

    /// <inheritdoc />
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateInteraction();
    }

    /// <inheritdoc />
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateInteraction();
    }

    private static void OnInteractionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((DynamicScrollBar)d).UpdateInteraction();

    private void UpdateInteraction()
    {
        if (!IsLoaded)
        {
            return;
        }

        _hideTimer?.Stop();
        if (IsScrolling || IsMouseOver)
        {
            if (!IsInteracted)
            {
                SetCurrentValue(IsInteractedProperty, true);
            }
        }
        else if (IsInteracted)
        {
            if (Timeout <= 0)
            {
                EndInteraction();
                return;
            }

            if (_hideTimer is null)
            {
                _hideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
                _hideTimer.Tick += (_, _) => EndInteraction();
            }

            _hideTimer.Interval = TimeSpan.FromMilliseconds(Timeout);
            _hideTimer.Start();
        }
    }

    private void EndInteraction()
    {
        _hideTimer?.Stop();
        if (IsInteracted)
        {
            SetCurrentValue(IsInteractedProperty, false);
        }
    }
}
