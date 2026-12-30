using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Bloatware;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using AppXPackage = optimizerDuck.Domain.Optimizations.Models.Bloatware.AppXPackage;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class BloatwareViewModel : ViewModel
{
    private List<AppXPackage> _allPackages = [];

    private readonly BloatwareService _bloatwareService;
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<BloatwareViewModel> _logger;
    private readonly ToolRunPresenter _presenter;
    private bool _suppressSelectionUpdates;
    private int _visit;

    internal CrossPageEventBus InventoryRevisions { get; init; } = CrossPageEventBus.Shared;
    internal OperationLifetime Lifetime { get; init; } = OperationLifetime.Shared;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _selectedRiskFilterIndex; // 0=All, 1=Safe, 2=Caution

    [ObservableProperty]
    private int _selectedSortByIndex; // 0=Name, 1=Publisher, 2=Risk

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasData))]
    [NotifyPropertyChangedFor(nameof(CanSelectPackages))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectAllSafeCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectPackages))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectAllSafeCommand))]
    private bool _hasLoadFailed;

    [ObservableProperty]
    private string? _removalFailure;

    [ObservableProperty]
    private bool _isRemovalFailureOpen;

    public BloatwareViewModel(
        BloatwareService bloatwareService,
        ToolRunPresenter presenter,
        IContentDialogService contentDialogService,
        ILogger<BloatwareViewModel> logger
    )
    {
        _bloatwareService = bloatwareService;
        _presenter = presenter;
        _contentDialogService = contentDialogService;
        _logger = logger;
    }

    public RangeObservableCollection<AppXPackage> AppxPackages { get; } = [];

    private int _selectedCount;

    public bool HasSelectedItems => _selectedCount > 0;
    public int SelectedCount => _selectedCount;
    public bool HasData => !IsLoading && _allPackages.Count > 0;
    public bool CanSelectPackages => !IsLoading && !HasLoadFailed;
    public bool HasSafePackages => AppxPackages.Any(x => x.Risk == AppRisk.Safe);

    public bool IsAllSafeSelected =>
        HasSafePackages && AppxPackages.Where(x => x.Risk == AppRisk.Safe).All(x => x.IsSelected);

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedRiskFilterIndexChanged(int value) => ApplyFilter();

    partial void OnSelectedSortByIndexChanged(int value) => ApplyFilter();

    protected override Task InitializeOnceAsync() => RefreshAsync();

    public override Task OnNavigatedToAsync() =>
        IsInitialized && HasLoadFailed ? RefreshAsync() : base.OnNavigatedToAsync();

    public override void OnNavigatedFrom() => _visit++;

    private void ApplyFilter()
    {
        var query = _allPackages.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.Trim();
            query = query.Where(p =>
                p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.PackageFullName.Contains(search, StringComparison.OrdinalIgnoreCase)
            );
        }

        query = SelectedRiskFilterIndex switch
        {
            1 => query.Where(p => p.Risk == AppRisk.Safe),
            2 => query.Where(p => p.Risk == AppRisk.Caution),
            _ => query,
        };

        query = SelectedSortByIndex switch
        {
            0 => query.OrderBy(p => p.Name),
            1 => query.OrderBy(p => p.Publisher),
            2 => query.OrderBy(p => p.Risk),
            _ => query,
        };

        var filtered = query.ToList();
        if (AppxPackages.SequenceEqual(filtered))
            return;

        foreach (var package in AppxPackages)
            package.PropertyChanged -= Item_PropertyChanged;

        _selectedCount = 0;
        foreach (var p in filtered)
        {
            p.PropertyChanged += Item_PropertyChanged;
            if (p.IsSelected)
                _selectedCount++;
        }

        AppxPackages.ReplaceAll(filtered);
        UpdateProperties();
    }

    #region Property Changed

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppXPackage.IsSelected))
        {
            if (sender is AppXPackage pkg)
                _selectedCount += pkg.IsSelected ? 1 : -1;

            if (!_suppressSelectionUpdates)
                UpdateProperties();
        }
    }

    #endregion Property Changed

    #region Helpers

    private void UpdateProperties()
    {
        OnPropertyChanged(nameof(HasSelectedItems));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSafePackages));
        OnPropertyChanged(nameof(IsAllSafeSelected));
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }

    #endregion Helpers

    #region Commands

    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    private async Task RemoveSelectedAsync(CancellationToken cancellationToken)
    {
        if (!CanRemoveSelected())
            return;

        var visit = _visit;
        var toRemove = AppxPackages.Where(x => x.IsSelected).ToList();
        var confirmationViewModel = new BloatwareConfirmationDialogViewModel(
            toRemove,
            _bloatwareService.RemoveProvisioned
        );

        var askForConfirmationDialog = new ContentDialog
        {
            Title = Loc.Instance["BloatwareDialog.Confirmation.Title", toRemove.Count],
            Content = new BloatwareConfirmationDialog { DataContext = confirmationViewModel },
            PrimaryButtonText = Loc.Instance["Button.Ok"],
            CloseButtonText = Loc.Instance["Button.Cancel"],
        };

        if (
            !await ConfirmRemovalAsync(askForConfirmationDialog, toRemove, visit, cancellationToken)
        )
            return;

        var unusualPackages = toRemove.Where(p => !BloatwareService.IsValidPackage(p)).ToList();
        if (unusualPackages.Count > 0)
        {
            var warningViewModel = new BloatwareConfirmationDialogViewModel(
                unusualPackages,
                confirmationViewModel.RemoveProvisioned
            );
            var warningDialog = new ContentDialog
            {
                Title = Loc.Instance["BloatwareDialog.UnusualWarning.Title"],
                Content = new BloatwareWarningDialog { DataContext = warningViewModel },
                PrimaryButtonText = Loc.Instance["Button.Ok"],
                CloseButtonText = Loc.Instance["Button.Cancel"],
            };

            if (!await ConfirmRemovalAsync(warningDialog, toRemove, visit, cancellationToken))
                return;
        }

        IsRemovalFailureOpen = false;
        RemovalFailure = null;
        var viewModel = new BloatwareRemovingDialogViewModel();
        viewModel.SetCurrentPackage(toRemove[0], 0, toRemove.Count);

        var dialog = new ContentDialog
        {
            Title = Loc.Instance["BloatwareDialog.Title", toRemove.Count],
            Content = new BloatwareRemovingDialog { DataContext = viewModel },
            IsFooterVisible = false,
        };

        var request = new OperationRequest(
            ToolSubjects.AppX,
            dialog.Title.ToString()!,
            _logger,
            RevertPersistence.Disabled,
            (_, context) =>
                RemovePackagesAsync(context, confirmationViewModel, viewModel, dialog.Dispatcher)
        );

        if (!CanContinueRemoval(toRemove, visit, cancellationToken))
            return;

        var showProgress = ShowProgressAsync(dialog);
        OptimizationResult removal;
        try
        {
            removal = await RunRemovalAsync(request, cancellationToken);
        }
        finally
        {
            if (!showProgress.IsCompleted)
                dialog.Hide();
            await showProgress;
        }

        await RefreshAfterRemovalAsync(removal, visit, cancellationToken);
    }

    private bool CanShowRemovalDialog(int visit, CancellationToken cancellationToken) =>
        visit == _visit
        && !cancellationToken.IsCancellationRequested
        && !Lifetime.IsStopping
        && _contentDialogService.GetDialogHostEx() is { Content: null } host
        && !host.Dispatcher.HasShutdownStarted;

    private bool CanContinueRemoval(
        IReadOnlyList<AppXPackage> selected,
        int visit,
        CancellationToken cancellationToken
    ) =>
        CanShowRemovalDialog(visit, cancellationToken)
        && CanRemoveSelected()
        && AppxPackages.Where(x => x.IsSelected).SequenceEqual(selected);

    internal async Task<bool> ConfirmRemovalAsync(
        ContentDialog dialog,
        IReadOnlyList<AppXPackage> selected,
        int visit,
        CancellationToken cancellationToken
    ) =>
        CanContinueRemoval(selected, visit, cancellationToken)
        && await _contentDialogService.ShowAsync(dialog, cancellationToken)
            == ContentDialogResult.Primary
        && CanContinueRemoval(selected, visit, cancellationToken);

    internal async Task<ApplyResult> RemovePackagesAsync(
        OpCall context,
        BloatwareConfirmationDialogViewModel selection,
        BloatwareRemovingDialogViewModel progress,
        Dispatcher dispatcher
    )
    {
        var count = selection.Items.Count;
        foreach (var item in selection.Items)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            await dispatcher.InvokeAsync(() =>
                progress.SetCurrentPackage(item.Package, item.Index - 1, count)
            );
            context.CancellationToken.ThrowIfCancellationRequested();
            await _bloatwareService.RemoveAppXPackageAsync(
                context,
                item.Package,
                selection.RemoveProvisioned
            );
            await dispatcher.InvokeAsync(() => progress.MarkPackageCompleted(item.Index, count));
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        return context.Changes.ToApplyResult();
    }

    internal async Task RefreshAfterRemovalAsync(
        OptimizationResult removal,
        int visit,
        CancellationToken cancellationToken
    )
    {
        await RefreshAsync();

        if (
            removal.Status
            is OptimizationSuccessResult.Failed
                or OptimizationSuccessResult.PartialSuccess
        )
        {
            var failed = removal
                .FailedSteps.Select(step => step.Name)
                .Distinct(StringComparer.Ordinal);
            var message =
                removal.Exception is not null || removal.FailedSteps.Count == 0
                    ? removal.Message
                    : Loc.Instance["Bloatware.Remove.Failed.Message", string.Join(", ", failed)];
            if (
                removal.Exception is OperationCanceledException
                || !CanShowRemovalDialog(visit, cancellationToken)
            )
            {
                RemovalFailure = message;
                IsRemovalFailureOpen = true;
                return;
            }

            await _contentDialogService.ShowSimpleDialogAsync(
                new SimpleContentDialogCreateOptions
                {
                    Title = Loc.Instance["Bloatware.Remove.Failed.Title"],
                    Content = message,
                    CloseButtonText = Loc.Instance["Button.Ok"],
                },
                CancellationToken.None
            );
        }
    }

    internal async Task<OptimizationResult> RunRemovalAsync(
        OperationRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _presenter.RunWithoutDialogAsync(request, cancellationToken);
        if (result.ModifiedSystem)
            InventoryRevisions.NotifyAppXRemoved();
        return result;
    }

    private async Task ShowProgressAsync(ContentDialog dialog)
    {
        try
        {
            await _contentDialogService.ShowAsync(dialog, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not display the AppX removal progress dialog");
        }
    }

    private bool CanRemoveSelected() => CanSelectPackages && HasSelectedItems;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsLoading)
            return;

        IsLoading = true;
        try
        {
            if (Lifetime.IsStopping)
            {
                HasLoadFailed = true;
                return;
            }

            _allPackages = await _bloatwareService.GetAppXPackagesAsync();
            HasLoadFailed = false;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            HasLoadFailed = true;
            _logger.LogError(ex, "Failed to load AppX packages");
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSelectPackages))]
    private void SelectAllSafe()
    {
        if (!CanSelectPackages)
            return;

        var shouldDeselect = IsAllSafeSelected;
        _suppressSelectionUpdates = true;
        try
        {
            foreach (var package in AppxPackages)
            {
                if (package.Risk == AppRisk.Safe && package.IsSelected == shouldDeselect)
                    package.IsSelected = !shouldDeselect;
            }
        }
        finally
        {
            _suppressSelectionUpdates = false;
        }

        UpdateProperties();
    }

    #endregion Commands
}
