using System.Collections;
using System.Windows;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.Behaviors;

/// <summary>Forwards existing XAML bindings to the local WPF UI collection handler.</summary>
public static class NavigationViewMenuItemsBehavior
{
    /// <summary>Identifies the <c>ItemsSource</c> attached dependency property.</summary>
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.RegisterAttached(
            "ItemsSource",
            typeof(IEnumerable),
            typeof(NavigationViewMenuItemsBehavior),
            new PropertyMetadata(null, OnItemsSourceChanged)
        );

    /// <summary>Gets the collection synchronized to <see cref="NavigationView.MenuItems"/>.</summary>
    public static IEnumerable? GetItemsSource(DependencyObject obj) =>
        (IEnumerable?)obj.GetValue(ItemsSourceProperty);

    /// <summary>Sets the collection synchronized to <see cref="NavigationView.MenuItems"/>.</summary>
    public static void SetItemsSource(DependencyObject obj, IEnumerable? value) =>
        obj.SetValue(ItemsSourceProperty, value);

    private static void OnItemsSourceChanged(
        DependencyObject d,
        DependencyPropertyChangedEventArgs e
    )
    {
        if (d is NavigationView view)
            view.SetCurrentValue(NavigationView.MenuItemsSourceProperty, e.NewValue);
    }
}
