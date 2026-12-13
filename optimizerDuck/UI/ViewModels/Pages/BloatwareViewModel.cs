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
    private readonly List<AppXPackage> _allPackages = [];

    private readonly BloatwareService _bloatwareService;
    private readonly IContentDialogService _contentDialogService;
    private readonly ILogger<BloatwareViewModel> _logger;
    private readonly ToolRunPresenter _presenter;
    private bool _suppressSelectionUpdates;

    internal CrossPageEventBus InventoryRevisions { get; init; } = CrossPageEventBus.Shared;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _selectedRiskFilterIndex; // 0=All, 1=Safe, 2=Caution

    [ObservableProperty]
    private int _selectedSortByIndex; // 0=Name, 1=Publisher, 2=Risk

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    private bool isLoading;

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

        AppxPackages.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (AppXPackage p in e.NewItems)
                    p.PropertyChanged += Item_PropertyChanged;

            if (e.OldItems != null)
                foreach (AppXPackage p in e.OldItems)
                    p.PropertyChanged -= Item_PropertyChanged;

            UpdateProperties();
            RemoveSelectedCommand.NotifyCanExecuteChanged();
        };
    }

    public RangeObservableCollection<AppXPackage> AppxPackages { get; } = [];

    private int _selectedCount;

    public bool HasSelectedItems => _selectedCount > 0;
    public int SelectedCount => _selectedCount;
    public bool HasData => _allPackages.Count > 0;
    public bool HasSafePackages => AppxPackages.Any(x => x.Risk == AppRisk.Safe);

    public bool IsAllSafeSelected =>
        HasSafePackages && AppxPackages.Where(x => x.Risk == AppRisk.Safe).All(x => x.IsSelected);

    private CancellationTokenSource? _searchCts;

    partial void OnSearchTextChanged(string value) => ScheduleApplyFilter();

    private void ScheduleApplyFilter()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        _ = Task.Run(
            async () =>
            {
                try
                {
                    await Task.Delay(250, token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                        await UiThread.InvokeAsync(ApplyFilter, DispatcherPriority.Background);
                }
                catch (OperationCanceledException) { }
            },
            token
        );
    }

    partial void OnSelectedRiskFilterIndexChanged(int value)
    {
        ApplyFilter();
    }

    partial void OnSelectedSortByIndexChanged(int value)
    {
        ApplyFilter();
    }

    protected override Task InitializeOnceAsync() => Refresh();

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

        DetachSelectionListeners();

        var filtered = query.ToList();
        _selectedCount = 0;
        foreach (var p in filtered)
        {
            p.PropertyChanged += Item_PropertyChanged;
            if (p.IsSelected)
                _selectedCount++;
        }

        AppxPackages.ReplaceAll(filtered);
    }

    private void ClearDisplayedPackages()
    {
        DetachSelectionListeners();
        _selectedCount = 0;
        AppxPackages.Clear();
    }

    private void DetachSelectionListeners()
    {
        // Detach PropertyChanged listeners before clearing to avoid unnecessary event overhead.
        foreach (var p in AppxPackages)
            p.PropertyChanged -= Item_PropertyChanged;
    }

    #region Property Changed

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppXPackage.IsSelected))
        {
            if (sender is AppXPackage pkg)
                _selectedCount += pkg.IsSelected ? 1 : -1;

            if (!_suppressSelectionUpdates)
            {
                UpdateProperties();
                RemoveSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    #endregion Property Changed

    #region Helpers

    private void UpdateProperties()
    {
        OnPropertyChanged(nameof(HasSelectedItems));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasSafePackages));
        OnPropertyChanged(nameof(IsAllSafeSelected));
    }

    #endregion Helpers

    #region Commands

    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    private async Task RemoveSelectedAsync(CancellationToken cancellationToken)
    {
        var toRemove = AppxPackages.Where(x => x.IsSelected).ToList();
        if (toRemove.Count == 0 || IsLoading)
            return;

        var removeProvisioned = _bloatwareService.RemoveProvisioned;
        var confirmationViewModel = new BloatwareConfirmationDialogViewModel(toRemove);

        var askForConfirmationDialog = new ContentDialog
        {
            Title = Loc.Instance["BloatwareDialog.Confirmation.Title", toRemove.Count],
            Content = new BloatwareConfirmationDialog { DataContext = confirmationViewModel },
            PrimaryButtonText = Loc.Instance["Button.Ok"],
            CloseButtonText = Loc.Instance["Button.Cancel"],
        };

        var result = await _contentDialogService.ShowAsync(
            askForConfirmationDialog,
            cancellationToken
        );
        if (result != ContentDialogResult.Primary)
            return;

        var unusualPackages = toRemove.Where(p => !BloatwareService.IsValidPackage(p)).ToList();
        if (unusualPackages.Count > 0)
        {
            var warningViewModel = new BloatwareConfirmationDialogViewModel(unusualPackages);
            var warningDialog = new ContentDialog
            {
                Title = Loc.Instance["BloatwareDialog.UnusualWarning.Title"],
                Content = new BloatwareWarningDialog { DataContext = warningViewModel },
                PrimaryButtonText = Loc.Instance["Button.Ok"],
                CloseButtonText = Loc.Instance["Button.Cancel"],
            };

            var warningResult = await _contentDialogService.ShowAsync(
                warningDialog,
                cancellationToken
            );
            if (warningResult != ContentDialogResult.Primary)
                return;
        }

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
            async (_, context) =>
            {
                for (var i = 0; i < toRemove.Count; i++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var item = toRemove[i];
                    var index = i;
                    await dialog.Dispatcher.InvokeAsync(() =>
                        viewModel.SetCurrentPackage(item, index, toRemove.Count)
                    );
                    await _bloatwareService.RemoveAppXPackageAsync(
                        context,
                        item,
                        removeProvisioned
                    );
                    await dialog.Dispatcher.InvokeAsync(() =>
                        viewModel.MarkPackageCompleted(index + 1, toRemove.Count)
                    );
                }

                context.CancellationToken.ThrowIfCancellationRequested();
                return context.Changes.ToApplyResult();
            }
        );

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

        await Refresh();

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

    private bool CanRemoveSelected()
    {
        return !IsLoading && HasSelectedItems;
    }

    [RelayCommand]
    private async Task Refresh()
    {
        if (IsLoading)
            return;

        IsLoading = true;
        _allPackages.Clear();
        ClearDisplayedPackages();
        UpdateProperties();

        try
        {
            var appxPackages = await _bloatwareService.GetAppXPackagesAsync();
            _allPackages.AddRange(appxPackages);
            ApplyFilter();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void SelectAllSafe()
    {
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
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }

    #endregion Commands
}
