using System.Collections.ObjectModel;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.Pages.Customize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Customize.Categories;

[CustomizeCategory(PageType = typeof(TaskbarFeatureCategory))]
public sealed class TaskbarSettings : LocalizedObject, ICustomizeCategory
{
    public string Name => Loc.Instance[$"Customize.{nameof(TaskbarSettings)}.Name"];
    public string Description => Loc.Instance[$"Customize.{nameof(TaskbarSettings)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.WindowApps24;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.Taskbar;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];
}
