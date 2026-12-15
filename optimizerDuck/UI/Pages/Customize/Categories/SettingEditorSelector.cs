using System.Windows;
using System.Windows.Controls;
using optimizerDuck.UI.ViewModels.Customize;

namespace optimizerDuck.UI.Pages.Customize;

/// <summary>
/// A setting's control type is fixed. Re-select on a new item so WPF removes the previous
/// editor before its two-way bindings can observe a value of a different type.
/// </summary>
internal sealed class SettingEditorSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is CustomizeItemViewModel setting && container is FrameworkElement presenter
            ? (DataTemplate)presenter.FindResource(setting.ControlType)
            : null;
}
