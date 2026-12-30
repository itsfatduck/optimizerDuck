using optimizerDuck.UI.ViewModels.Customize;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Customize.Models;

public sealed record CustomizeSection(
    string Name,
    IReadOnlyList<CustomizeItemViewModel> Features,
    SettingGroup? Group = null
);

public sealed record SettingGroup(
    string Title,
    string Description,
    SymbolRegular Icon,
    IReadOnlyList<CustomizeItemViewModel> Features
);
