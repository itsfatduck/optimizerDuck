using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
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
    public bool IsAllScanned => CleanupItems.Count > 0 && CleanupItems.All(i => i.IsScanned);
    public int SelectedCount => CleanupItems.Count(i => i.IsSelected);
    public long TotalSelectedSizeBytes =>
        CleanupItems.Where(i => i.IsSelected).Sum(i => i.SizeBytes);
    public string TotalSelectedSizeFormatted => CleanupItem.FormatBytes(TotalSelectedSizeBytes);
    public long TotalSelectedFileCount =>
        CleanupItems.Where(i => i.IsSelected).Sum(i => i.FileCount);
    public long TotalSizeBytes => CleanupItems.Sum(i => i.SizeBytes);
    public string TotalSizeFormatted => CleanupItem.FormatBytes(TotalSizeBytes);
    public long TotalFileCount => CleanupItems.Sum(i => i.FileCount);
    public bool CanClean =>
        SelectedCount > 0 && TotalSelectedSizeBytes > 0 && !IsCleaning && !IsScanning;
    public bool IsAllSelected =>
        CleanupItems.Count > 0
        && CleanupItems.All(i => !i.IsScanned || i.SizeBytes == 0 || i.IsSelected);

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

        if (!IsAllScanned && !IsScanning)
        {
            _ = ScanAsync();
        }

        ApplySort();

        foreach (var item in CleanupItems)
            if (item.SizeBytes == 0)
                item.IsSelected = false;

        UpdateProperties();
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsScanning || IsCleaning)
            return;

        IsScanning = true;
        try
        {
            await diskCleanupService.ScanAllAsync(CleanupItems);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to scan cleanup items");
        }
        finally
        {
            IsScanning = false;
            UpdateProperties();
        }
    }

    [RelayCommand]
    private async Task CleanItemAsync(CleanupItem? item, CancellationToken cancellationToken)
    {
        if (item is null || item.SizeBytes <= 0 || IsCleaning || IsScanning)
            return;

        IsCleaning = true;
        try
        {
            await RunCleanupAsync([item], cancellationToken);
        }
        finally
        {
            IsCleaning = false;
        }
    }

    [RelayCommand]
    private async Task CleanSelectedAsync(CancellationToken cancellationToken)
    {
        if (!CanClean)
            return;

        var selected = CleanupItems.Where(item => item.IsSelected && item.SizeBytes > 0).ToArray();
        IsCleaning = true;
        try
        {
            if (await ConfirmCleanupAsync(selected, cancellationToken))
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
        var dialog = new ContentDialog
        {
            Title = Loc.Instance["DiskCleanup.Dialog.Confirmation.Title", selected.Length],
            Content = new DiskCleanupConfirmationDialog
            {
                DataContext = new DiskCleanupConfirmationDialogViewModel(selected, summary),
            },
            PrimaryButtonText = Loc.Instance["DiskCleanup.Button.CleanSelected", formattedSize],
            CloseButtonText = Loc.Instance["Common.Cancel"],
        };
        return await contentDialogService.ShowAsync(dialog, cancellationToken)
            == ContentDialogResult.Primary;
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
            await RescanItemsAsync();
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
    private async Task RefreshItemAsync(CleanupItem? item)
    {
        if (item is null || IsCleaning || IsScanning)
            return;

        await diskCleanupService.ScanAsync(item);

        if (item.SizeBytes == 0)
            item.IsSelected = false;

        UpdateProperties();
        ApplySort();
    }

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
            Process.Start(new ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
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

    private async Task RescanItemsAsync()
    {
        IsScanning = true;
        try
        {
            await diskCleanupService.ScanAllAsync(CleanupItems);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to refresh cleanup items");
        }
        finally
        {
            IsScanning = false;
            UpdateProperties();
            ApplySort();
        }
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
