using optimizerDuck.UI.ViewModels.Pages;

namespace optimizerDuck.UI.Pages.Customize.Categories;

public sealed class PreferencesFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);

public sealed class SystemFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);

public sealed class TaskbarFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);

public sealed class FileExplorerFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);

public sealed class GamingFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);

public sealed class DesktopFeatureCategory(CustomizeCategoryViewModel viewModel)
    : CustomizeCategoryPage(viewModel);
