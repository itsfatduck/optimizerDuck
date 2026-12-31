using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.UI;
using optimizerDuck.UI.Dialogs;
using optimizerDuck.UI.ViewModels.Dialogs;
using Wpf.Ui;
using Wpf.Ui.Controls;
using CleanupItem = optimizerDuck.Domain.Optimizations.Models.Cleanup.CleanupItem;

namespace optimizerDuck.UI.ViewModels.Pages;

public partial class DiskCleanupViewModel(
    DiskCleanupService diskCleanupService,
    ToolRunPresenter presenter,
    ISnackbarService snackbarService,
    IContentDialogService contentDialogService,
    ILogger<DiskCleanupViewModel> logger
) : ViewModel
{
    [ObservableProperty]
    private ObservableCollection<CleanupItem> _cleanupItems = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    private bool _isCleaning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasData))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClean))]
    private bool _isScanning;

    private List<CleanupItem> _originalOrder = [];

    [ObservableProperty]
    private int _selectedSortByIndex; // 0=Size, 1=Name, 2=Path

    public bool HasData => CleanupItems.Count > 0 && !IsLoading;
    public bool HasScanErrors => CleanupItems.Any(i => i.HasScanErrors);
    public bool IsAllScanned =>
        CleanupItems.Count > 0 && CleanupItems.All(i => i.IsScanned && !i.HasScanErrors);
    public int SelectedCount => CleanupItems.Count(IsSelectedForCleanup);
    public long TotalSelectedSizeBytes =>
        CleanupItems.Where(IsSelectedForCleanup).Sum(i => i.SizeBytes);
    public string TotalSelectedSizeFormatted => CleanupItem.FormatBytes(TotalSelectedSizeBytes);
    public long TotalSelectedFileCount =>
        CleanupItems.Where(IsSelectedForCleanup).Sum(i => i.FileCount);
    public long TotalSizeBytes => CleanupItems.Sum(i => i.SizeBytes);
    public string TotalSizeFormatted => CleanupItem.FormatBytes(TotalSizeBytes);
    public long TotalFileCount => CleanupItems.Sum(i => i.FileCount);
    public bool CanClean =>
        SelectedCount > 0 && TotalSelectedSizeBytes > 0 && !IsCleaning && !IsScanning;
    public bool IsAllSelected =>
        CleanupItems.Any(IsSelectedForCleanup)
        && CleanupItems.All(i => !i.IsScanned || i.SizeBytes == 0 || i.IsSelected);

    private static bool IsSelectedForCleanup(CleanupItem item) =>
        item.IsSelected && item.IsScanned && item.SizeBytes > 0;

    partial void OnSelectedSortByIndexChanged(int value)
    {
        ApplySort();
    }

    protected override async Task InitializeOnceAsync()
    {
        IsLoading = true;
        try
        {
            var items = DiskCleanupService.GetCleanupItems();
            CleanupItems = new ObservableCollection<CleanupItem>(items.ToArray());
            _originalOrder = [.. items];

            foreach (var item in CleanupItems)
                item.PropertyChanged += (_, e) =>
                {
                    if (
                        e.PropertyName
                        is nameof(CleanupItem.IsSelected)
                            or nameof(CleanupItem.SizeBytes)
                            or nameof(CleanupItem.FileCount)
                    )
                        UpdateProperties();
                };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load cleanup items");
        }
        finally
        {
            IsLoading = false;
            UpdateProperties();
        }
    }

    /// <inheritdoc />
    public override async Task OnNavigatedToAsync()
    {
        await base.OnNavigatedToAsync();

        if (IsScanning || IsCleaning)
            return;

        UpdateScanResults(CleanupItems);
        if (!IsAllScanned)
            _ = ScanAsync();
    }

    [RelayCommand]
    private Task ScanAsync() =>
        IsScanning || IsCleaning ? Task.CompletedTask : RescanItemsAsync(CleanupItems);

    [RelayCommand]
    private Task CleanItemAsync(CleanupItem? item, CancellationToken cancellationToken) =>
        item?.ShowActions == true && !IsCleaning && !IsScanning
            ? RequestCleanupAsync([item], cancellationToken)
            : Task.CompletedTask;

    [RelayCommand]
    private Task CleanSelectedAsync(CancellationToken cancellationToken) =>
        CanClean
            ? RequestCleanupAsync(
                CleanupItems.Where(IsSelectedForCleanup).ToArray(),
                cancellationToken
            )
            : Task.CompletedTask;

    private async Task RequestCleanupAsync(
        CleanupItem[] selected,
        CancellationToken cancellationToken
    )
    {
        IsCleaning = true;
        try
        {
            if (
                await ConfirmCleanupAsync(selected, cancellationToken)
                && !cancellationToken.IsCancellationRequested
            )
                await RunCleanupAsync(selected, cancellationToken);
        }
        finally
        {
            IsCleaning = false;
        }
    }

    private async Task<bool> ConfirmCleanupAsync(
        CleanupItem[] selected,
        CancellationToken cancellationToken
    )
    {
        var formattedSize = CleanupItem.FormatBytes(selected.Sum(item => item.SizeBytes));
        var summary = Loc.Instance[
            "DiskCleanup.Dialog.Confirmation.Summary",
            formattedSize,
            selected.Length,
            selected.Sum(item => item.FileCount)
        ];
        if (selected.Any(item => item.HasScanErrors))
            summary += $"\n{Loc.Instance["DiskCleanup.Scan.Incomplete"]}";

        var dialog = new ContentDialog
        {
            Title =
                selected.Length == 1
                    ? selected[0].Name
                    : Loc.Instance["DiskCleanup.Dialog.Confirmation.Title", selected.Length],
            Content = new DiskCleanupConfirmationDialog
            {
                DataContext = new DiskCleanupConfirmationDialogViewModel(selected, summary),
            },
            PrimaryButtonText =
                selected.Length == 1
                    ? Loc.Instance["DiskCleanup.Button.Clean"]
                    : Loc.Instance["DiskCleanup.Button.CleanSelected", formattedSize],
            PrimaryButtonAppearance = ControlAppearance.Danger,
            CloseButtonText = Loc.Instance["Common.Cancel"],
            DefaultButton = ContentDialogButton.Close,
        };
        try
        {
            return await contentDialogService.ShowAsync(dialog, cancellationToken)
                == ContentDialogResult.Primary;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task RunCleanupAsync(CleanupItem[] items, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var completed = new List<CleanupItem>(items.Length);
        long freedBytes = 0;
        var request = new OperationRequest(
            ToolSubjects.DiskCleanup,
            Loc.Instance["DiskCleanup.Header.Title"],
            logger,
            RevertPersistence.Disabled,
            async (_, context) =>
            {
                foreach (var item in items)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var cleanup = await diskCleanupService
                        .CleanAsync(context, item)
                        .ConfigureAwait(false);
                    freedBytes += cleanup.FreedBytes;
                    if (cleanup.Succeeded)
                        completed.Add(item);
                }

                context.CancellationToken.ThrowIfCancellationRequested();
                return context.Changes.ToApplyResult();
            }
        );

        foreach (var item in items)
            item.IsCleaning = true;
        try
        {
            var result = await presenter.RunWithoutDialogAsync(request, cancellationToken);
            foreach (var item in completed)
                item.IsSelected = false;

            ReportCleanup(result, freedBytes, stopwatch.Elapsed);
        }
        finally
        {
            foreach (var item in items)
                item.IsCleaning = false;
            await RescanItemsAsync(CleanupItems, cleanupTargets: items);
        }
    }

    private void ReportCleanup(OptimizationResult result, long freedBytes, TimeSpan elapsed)
    {
        var (title, message, appearance, icon) = result.Status switch
        {
            OptimizationSuccessResult.Success => (
                Loc.Instance["DiskCleanup.Complete.Title"],
                FreedSpaceMessage(),
                ControlAppearance.Success,
                SymbolRegular.CheckmarkCircle24
            ),
            OptimizationSuccessResult.NothingToDo => (
                Loc.Instance["Optimization.Apply.Snackbar.NothingToDo.Title"],
                string.Empty,
                ControlAppearance.Secondary,
                SymbolRegular.Info24
            ),
            OptimizationSuccessResult.PartialSuccess => (
                Loc.Instance["DiskCleanup.Error.Title"],
                freedBytes > 0 ? $"{ErrorMessage()}\n{FreedSpaceMessage()}" : ErrorMessage(),
                ControlAppearance.Caution,
                SymbolRegular.Warning24
            ),
            _ => (
                Loc.Instance["DiskCleanup.Error.Title"],
                ErrorMessage(),
                ControlAppearance.Danger,
                SymbolRegular.ErrorCircle24
            ),
        };
        snackbarService.Show(
            title,
            message,
            appearance,
            new SymbolIcon { Symbol = icon, Filled = true },
            TimeSpan.FromSeconds(5)
        );

        string FreedSpaceMessage() =>
            Loc.Instance[
                "DiskCleanup.Complete.Message",
                CleanupItem.FormatBytes(freedBytes),
                $"{elapsed.TotalSeconds:0.0}s"
            ];
        string ErrorMessage() =>
            result.Exception is OperationCanceledException
                ? result.Message
                : Loc.Instance["DiskCleanup.Error.Message"];
    }

    [RelayCommand]
    private Task RefreshItemAsync(CleanupItem? item) =>
        item is null || IsCleaning || IsScanning ? Task.CompletedTask : RescanItemsAsync([item]);

    [RelayCommand]
    private void ToggleSelectAll()
    {
        if (IsAllSelected)
            DeselectAll();
        else
            SelectAll();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var item in CleanupItems)
            if (item.IsScanned && item.SizeBytes > 0)
                item.IsSelected = true;

        UpdateProperties();
    }

    [RelayCommand]
    private void DeselectAll()
    {
        foreach (var item in CleanupItems)
            item.IsSelected = false;

        UpdateProperties();
    }

    [RelayCommand]
    private void OpenFolder(CleanupItem item)
    {
        if (item?.CanOpenFolder != true)
            return;

        try
        {
            WindowsShell.Open(item.Path);
            logger.LogInformation("Opened folder: {Path}", item.Path);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to open folder: {Path}", item.Path);
            snackbarService.Show(
                Loc.Instance["Snackbar.OpenFailed.Title"],
                Loc.Instance["Snackbar.OpenFailed.Message"],
                ControlAppearance.Danger,
                new SymbolIcon { Symbol = SymbolRegular.ErrorCircle24, Filled = true },
                TimeSpan.FromSeconds(3)
            );
        }
    }

    private async Task RescanItemsAsync(
        IEnumerable<CleanupItem> items,
        CleanupItem[]? cleanupTargets = null
    )
    {
        IsScanning = true;
        try
        {
            await diskCleanupService.ScanAllAsync(items);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to refresh cleanup items");
        }
        finally
        {
            IsScanning = false;
            UpdateScanResults(cleanupTargets is null ? items : items.Except(cleanupTargets));
        }
    }

    private void UpdateScanResults(IEnumerable<CleanupItem> itemsToCheck)
    {
        foreach (var item in itemsToCheck)
            if (item.SizeBytes == 0 && !item.HasScanErrors)
                item.IsSelected = false;

        ApplySort();
        UpdateProperties();
    }

    private void ApplySort()
    {
        var sorted = SelectedSortByIndex switch
        {
            0 => CleanupItems.OrderByDescending(i => i.SizeBytes).ToList(),
            1 => CleanupItems.OrderBy(i => i.Name).ToList(),
            2 => CleanupItems.OrderBy(i => i.Path).ToList(),
            _ => _originalOrder.ToList(),
        };

        for (var i = 0; i < sorted.Count; i++)
        {
            var currentIndex = CleanupItems.IndexOf(sorted[i]);
            if (currentIndex != i)
                CleanupItems.Move(currentIndex, i);
        }
    }

    private void UpdateProperties()
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsAllScanned));
        OnPropertyChanged(nameof(HasScanErrors));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(TotalSelectedSizeBytes));
        OnPropertyChanged(nameof(TotalSelectedSizeFormatted));
        OnPropertyChanged(nameof(TotalSelectedFileCount));
        OnPropertyChanged(nameof(TotalSizeBytes));
        OnPropertyChanged(nameof(TotalSizeFormatted));
        OnPropertyChanged(nameof(TotalFileCount));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(IsAllSelected));
    }
}
