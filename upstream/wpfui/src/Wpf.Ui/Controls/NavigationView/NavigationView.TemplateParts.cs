// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

// Based on Windows UI Library
// Copyright(c) Microsoft Corporation.All rights reserved.

// ReSharper disable once CheckNamespace
namespace Wpf.Ui.Controls;

/// <content>
/// Defines the template parts for the <see cref="NavigationView"/> control
/// </content>
[TemplatePart(
    Name = TemplateElementNavigationViewContentPresenter,
    Type = typeof(NavigationViewContentPresenter)
)]
[TemplatePart(
    Name = TemplateElementMenuItemsItemsControl,
    Type = typeof(System.Windows.Controls.ItemsControl)
)]
[TemplatePart(
    Name = TemplateElementFooterMenuItemsItemsControl,
    Type = typeof(System.Windows.Controls.ItemsControl)
)]
[TemplatePart(Name = TemplateElementBackButton, Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(Name = TemplateElementToggleButton, Type = typeof(System.Windows.Controls.Button))]
[TemplatePart(
    Name = TemplateElementAutoSuggestBoxSymbolButton,
    Type = typeof(System.Windows.Controls.Button)
)]
public partial class NavigationView
{
    /// <summary>
    /// Template element represented by the <c>PART_MenuItemsItemsControl</c> name.
    /// </summary>
    private const string TemplateElementNavigationViewContentPresenter =
        "PART_NavigationViewContentPresenter";

    /// <summary>
    /// Template element represented by the <c>PART_MenuItemsItemsControl</c> name.
    /// </summary>
    private const string TemplateElementMenuItemsItemsControl = "PART_MenuItemsItemsControl";

    /// <summary>
    /// Template element represented by the <c>PART_FooterMenuItemsItemsControl</c> name.
    /// </summary>
    private const string TemplateElementFooterMenuItemsItemsControl = "PART_FooterMenuItemsItemsControl";

    /// <summary>
    /// Template element represented by the <c>PART_BackButton</c> name.
    /// </summary>
    private const string TemplateElementBackButton = "PART_BackButton";

    /// <summary>
    /// Template element represented by the <c>PART_ToggleButton</c> name.
    /// </summary>
    private const string TemplateElementToggleButton = "PART_ToggleButton";

    /// <summary>
    /// Template element represented by the <c>PART_AutoSuggestBoxSymbolButton</c> name.
    /// </summary>
    private const string TemplateElementAutoSuggestBoxSymbolButton = "PART_AutoSuggestBoxSymbolButton";

    /// <summary>
    /// Gets or sets the control responsible for rendering the content.
    /// </summary>
    protected NavigationViewContentPresenter NavigationViewContentPresenter { get; set; } = null!;

    /// <summary>
    /// Gets or sets the control located at the top of the pane with left arrow icon.
    /// </summary>
    protected System.Windows.Controls.ItemsControl MenuItemsItemsControl { get; set; } = null!;

    /// <summary>
    /// Gets or sets the control located at the top of the pane with hamburger icon.
    /// </summary>
    protected System.Windows.Controls.ItemsControl FooterMenuItemsItemsControl { get; set; } = null!;

    /// <summary>
    /// Gets or sets the control located at the top of the pane with left arrow icon.
    /// </summary>
    protected System.Windows.Controls.Button? BackButton { get; set; }

    /// <summary>
    /// Gets or sets the control located at the top of the pane with hamburger icon.
    /// </summary>
    protected System.Windows.Controls.Button? ToggleButton { get; set; }

    /// <summary>
    /// Gets or sets the control that is visitable if PaneDisplayMode="Left" and in compact state
    /// </summary>
    protected System.Windows.Controls.Button? AutoSuggestBoxSymbolButton { get; set; }

    private System.Windows.Threading.DispatcherOperation? _focusRequest;
    private bool _eventsAttached;

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.Property == TemplateProperty && e.OldValue is System.Windows.Controls.ControlTemplate)
        {
            DetachTemplateEvents();

            // The pane loses its base Width before its animation clock stops during template teardown.
            if (GetTemplateChild("PaneGrid") is FrameworkElement { HasAnimatedProperties: true } pane)
            {
                pane.Width = pane.ActualWidth;
            }
        }

        base.OnPropertyChanged(e);
    }

    /// <inheritdoc />
    public override void OnApplyTemplate()
    {
        DetachTemplateEvents();

        // Frame.Navigate queues the swap. Content can still be the previous page.
        object? content = _pendingContent ?? NavigationViewContentPresenter?.Content;
        if (NavigationViewContentPresenter is not null)
        {
            MenuItemsItemsControl.ClearValue(System.Windows.Controls.ItemsControl.ItemsSourceProperty);
            FooterMenuItemsItemsControl.ClearValue(System.Windows.Controls.ItemsControl.ItemsSourceProperty);
            _ = NavigationViewContentPresenter.Navigate(null);
        }

        base.OnApplyTemplate();

        NavigationViewContentPresenter = GetTemplateChild<NavigationViewContentPresenter>(
            TemplateElementNavigationViewContentPresenter
        );
        MenuItemsItemsControl = GetTemplateChild<System.Windows.Controls.ItemsControl>(
            TemplateElementMenuItemsItemsControl
        );
        FooterMenuItemsItemsControl = GetTemplateChild<System.Windows.Controls.ItemsControl>(
            TemplateElementFooterMenuItemsItemsControl
        );

        MenuItemsItemsControl.SetCurrentValue(
            System.Windows.Controls.ItemsControl.ItemsSourceProperty,
            MenuItems
        );
        FooterMenuItemsItemsControl.SetCurrentValue(
            System.Windows.Controls.ItemsControl.ItemsSourceProperty,
            FooterMenuItems
        );

        AutoSuggestBoxSymbolButton =
            GetTemplateChild(TemplateElementAutoSuggestBoxSymbolButton) as System.Windows.Controls.Button;
        BackButton = GetTemplateChild(TemplateElementBackButton) as System.Windows.Controls.Button;
        ToggleButton = GetTemplateChild(TemplateElementToggleButton) as System.Windows.Controls.Button;
        if (IsLoaded)
        {
            AttachTemplateEvents();
        }

        if (content is not null)
        {
            _pendingContent = content;
            _ = NavigationViewContentPresenter.Navigate(content);
        }
    }

    private void AttachTemplateEvents()
    {
        if (_eventsAttached || Template is null || NavigationViewContentPresenter is null)
        {
            return;
        }

        _eventsAttached = true;
        if (AutoSuggestBox is { } box)
        {
            box.SuggestionChosen += AutoSuggestBoxOnSuggestionChosen;
            box.QuerySubmitted += AutoSuggestBoxOnQuerySubmitted;
        }

        if (BreadcrumbBar is { } bar)
        {
            bar.ItemClicked += BreadcrumbBarOnItemClicked;
        }

        NavigationViewContentPresenter.Navigated += OnNavigationViewContentPresenterNavigated;
        if (BackButton is not null)
        {
            BackButton.Click += OnBackButtonClick;
        }

        if (ToggleButton is not null)
        {
            ToggleButton.Click += OnToggleButtonClick;
        }

        if (AutoSuggestBoxSymbolButton is not null)
        {
            AutoSuggestBoxSymbolButton.Click += AutoSuggestBoxSymbolButtonOnClick;
        }
    }

    private void DetachTemplateEvents()
    {
        _ = _focusRequest?.Abort();
        _focusRequest = null;
        if (!_eventsAttached)
        {
            return;
        }

        _eventsAttached = false;
        if (AutoSuggestBox is { } box)
        {
            box.SuggestionChosen -= AutoSuggestBoxOnSuggestionChosen;
            box.QuerySubmitted -= AutoSuggestBoxOnQuerySubmitted;
        }

        if (BreadcrumbBar is { } bar)
        {
            bar.ItemClicked -= BreadcrumbBarOnItemClicked;
        }

        NavigationViewContentPresenter.Navigated -= OnNavigationViewContentPresenterNavigated;
        if (BackButton is not null)
        {
            BackButton.Click -= OnBackButtonClick;
        }

        if (ToggleButton is not null)
        {
            ToggleButton.Click -= OnToggleButtonClick;
        }

        if (AutoSuggestBoxSymbolButton is not null)
        {
            AutoSuggestBoxSymbolButton.Click -= AutoSuggestBoxSymbolButtonOnClick;
        }
    }

    protected T GetTemplateChild<T>(string name)
        where T : DependencyObject
    {
        if (GetTemplateChild(name) is not T dependencyObject)
        {
            throw new ArgumentNullException(name);
        }

        return dependencyObject;
    }
}
