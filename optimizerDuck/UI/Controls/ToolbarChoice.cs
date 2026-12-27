using System.Windows;
using Wpf.Ui.Controls;

namespace optimizerDuck.UI.Controls;

internal sealed class ToolbarChoice : DependencyObject
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label),
        typeof(string),
        typeof(ToolbarChoice),
        new PropertyMetadata(string.Empty)
    );

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public SymbolRegular Icon { get; set; }

    public override string ToString() => Label;
}
