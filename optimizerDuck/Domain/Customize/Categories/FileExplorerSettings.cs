using System.Collections.ObjectModel;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.UI.Pages.Customize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Customize.Categories;

[CustomizeCategory(PageType = typeof(FileExplorerFeatureCategory))]
public sealed class FileExplorerSettings : LocalizedObject, ICustomizeCategory
{
    public string Name => Loc.Instance[$"Customize.{nameof(FileExplorerSettings)}.Name"];
    public string Description =>
        Loc.Instance[$"Customize.{nameof(FileExplorerSettings)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.FolderOpen24;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.FileExplorer;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];
}
