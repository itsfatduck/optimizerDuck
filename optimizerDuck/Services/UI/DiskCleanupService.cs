using System.IO;
using Microsoft.Extensions.Logging;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Services.System.Primitives;
using Wpf.Ui.Controls;
using CleanupItem = optimizerDuck.Domain.Optimizations.Models.Cleanup.CleanupItem;

namespace optimizerDuck.Services.UI;

public class DiskCleanupService
{
    private const string RecycleBinItemId = "RecycleBin";

    private readonly ILogger<DiskCleanupService> logger;
    private readonly string tempDirectory;
    private readonly Func<(RecycleBinService.RecycleBinTotals? Totals, int ErrorCode)> queryBin;
    private readonly Func<(bool Succeeded, int ErrorCode)> emptyBin;

    public DiskCleanupService(ILogger<DiskCleanupService> logger)
        : this(logger, Path.GetTempPath()) { }

    internal DiskCleanupService(
        ILogger<DiskCleanupService> logger,
        string tempDirectory,
        Func<(RecycleBinService.RecycleBinTotals? Totals, int ErrorCode)>? queryBin = null,
        Func<(bool Succeeded, int ErrorCode)>? emptyBin = null
    )
    {
        this.logger = logger;
        this.tempDirectory = tempDirectory;
        this.queryBin = queryBin ?? (() => RecycleBinService.QueryWithStatus());
        this.emptyBin = emptyBin ?? (() => RecycleBinService.Empty());
    }

    /// <summary>
    ///     Gets the available cleanup items.
    /// </summary>
    /// <returns>A list of cleanup items.</returns>
    public static List<CleanupItem> GetCleanupItems()
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData
        );
        var systemDrive = Path.GetPathRoot(windowsDir) ?? "C:\\";

        return
        [
            new CleanupItem
            {
                Id = "TempFiles",
                NameKey = "DiskCleanup.Item.TempFiles",
                DescriptionKey = "DiskCleanup.Item.TempFiles.Description",
                Path = Path.GetTempPath(),
                Icon = SymbolRegular.Document24,
            },
            new CleanupItem
            {
                Id = "SystemTemp",
                NameKey = "DiskCleanup.Item.SystemTemp",
                DescriptionKey = "DiskCleanup.Item.SystemTemp.Description",
                Path = Path.Combine(windowsDir, "Temp"),
                Icon = SymbolRegular.DocumentError24,
            },
            new CleanupItem
            {
                Id = "WindowsUpdate",
                NameKey = "DiskCleanup.Item.WindowsUpdate",
                DescriptionKey = "DiskCleanup.Item.WindowsUpdate.Description",
                Path = Path.Combine(windowsDir, @"SoftwareDistribution\Download"),
                Icon = SymbolRegular.ArrowDownload24,
            },
            new CleanupItem
            {
                Id = "Prefetch",
                NameKey = "DiskCleanup.Item.Prefetch",
                DescriptionKey = "DiskCleanup.Item.Prefetch.Description",
                Path = Path.Combine(windowsDir, "Prefetch"),
                Icon = SymbolRegular.Flash24,
            },
            new CleanupItem
            {
                Id = "Thumbnails",
                NameKey = "DiskCleanup.Item.Thumbnails",
                DescriptionKey = "DiskCleanup.Item.Thumbnails.Description",
                Path = Path.Combine(localAppData, @"Microsoft\Windows\Explorer"),
                Icon = SymbolRegular.Image24,
            },
            new CleanupItem
            {
                Id = RecycleBinItemId,
                NameKey = "DiskCleanup.Item.RecycleBin",
                DescriptionKey = "DiskCleanup.Item.RecycleBin.Description",
                // Not a directory: size and emptying come from the shell Recycle Bin APIs.
                Path = string.Empty,
                Icon = SymbolRegular.Delete24,
                IsCommand = true,
            },
            new CleanupItem
            {
                Id = "ErrorReports",
                NameKey = "DiskCleanup.Item.ErrorReports",
                DescriptionKey = "DiskCleanup.Item.ErrorReports.Description",
                Path = Path.Combine(localAppData, "CrashDumps"),
                Icon = SymbolRegular.Bug24,
            },
            new CleanupItem
            {
                Id = "OldWindowsInstallation",
                NameKey = "DiskCleanup.Item.OldWindowsInstallation",
                DescriptionKey = "DiskCleanup.Item.OldWindowsInstallation.Description",
                Path = Path.Combine(systemDrive, "Windows.old"),
                Icon = SymbolRegular.Building24,
            },
        ];
    }

    /// <summary>
    ///     Scans a cleanup item to calculate its size and file count.
    /// </summary>
    /// <param name="item">The cleanup item to scan.</param>
    public async Task ScanAsync(CleanupItem item)
    {
        item.IsScanning = true;
        try
        {
            if (item.Id == RecycleBinItemId)
            {
                var (totals, error) = await Task.Run(queryBin);
                if (totals is null)
                    logger.LogWarning("Could not scan the Recycle Bin ({NativeCode:X8})", error);
                item.SetScanResult(totals?.SizeBytes ?? 0, totals?.ItemCount ?? 0, totals is null);
            }
            else if (!item.IsCommand)
            {
                var metrics = await Task.Run(() =>
                    DiskCleanupTree.Process(item.Path, item.Id, tempDirectory, delete: false)
                );
                if (metrics.Failures > 0)
                    logger.LogWarning(
                        "Scan of {ItemId} missed {Failures} files or folders (first error {NativeCode})",
                        item.Id,
                        metrics.Failures,
                        metrics.FirstError
                    );
                item.SetScanResult(metrics.Size, metrics.Count, metrics.Failures > 0);
            }
            else
                item.SetScanResult(0, 0, hasErrors: true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to scan {ItemId}", item.Id);
            item.SetScanResult(0, 0, hasErrors: true);
        }
        finally
        {
            item.IsScanning = false;
        }
    }

    /// <summary>
    ///     Scans all cleanup items in parallel.
    /// </summary>
    /// <param name="items">The items to scan.</param>
    public async Task ScanAllAsync(IEnumerable<CleanupItem> items)
    {
        using var slots = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount, 2, 6));
        await Task.WhenAll(items.Select(ScanItemAsync));

        async Task ScanItemAsync(CleanupItem item)
        {
            await slots.WaitAsync();
            try
            {
                await ScanAsync(item);
            }
            finally
            {
                slots.Release();
            }
        }
    }

    internal Task<(long FreedBytes, bool Succeeded)> CleanAsync(OpCall call, CleanupItem item) =>
        Task.Run(
            () => item.Id == RecycleBinItemId ? CleanRecycleBin(call) : CleanDirectory(call, item),
            call.CancellationToken
        );

    private (long FreedBytes, bool Succeeded) CleanDirectory(OpCall call, CleanupItem item)
    {
        DiskCleanupTree.Metrics result;
        try
        {
            result = DiskCleanupTree.Process(
                item.Path,
                item.Id,
                tempDirectory,
                delete: true,
                call.CancellationToken
            );
        }
        catch (Exception ex)
            when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            RecordFailure(call, item.Id, ex.Message, ex.HResult);
            return (0, false);
        }

        if (result.Count > 0 || result.RemovedDirectories > 0)
            call.Changes.AddIrreversible(
                item.Id,
                $"Removed {result.Count} file(s) and {result.RemovedDirectories} empty folder(s); {result.Size} bytes."
            );

        if (result.Failures > 0)
            RecordFailure(
                call,
                item.Id,
                $"{result.Failures} file or folder operation(s) failed.",
                result.FirstError
            );
        else if (
            result.Count == 0
            && result.RemovedDirectories == 0
            && !call.CancellationToken.IsCancellationRequested
        )
            call.Changes.AddSkip(item.Id, "No eligible files or folders remained.");

        return (
            result.Size,
            result.Failures == 0 && !call.CancellationToken.IsCancellationRequested
        );
    }

    private (long FreedBytes, bool Succeeded) CleanRecycleBin(OpCall call)
    {
        var (before, queryError) = queryBin();
        if (before is null)
        {
            RecordFailure(call, RecycleBinItemId, "Could not query the Recycle Bin.", queryError);
            return (0, false);
        }
        if (before.ItemCount == 0)
        {
            call.Changes.AddSkip(RecycleBinItemId, "The Recycle Bin was already empty.");
            return (0, true);
        }

        call.CancellationToken.ThrowIfCancellationRequested();
        var (succeeded, emptyError) = emptyBin();
        var (after, verificationError) = queryBin();
        long freedBytes = 0;

        if (after is not null && after.ItemCount < before.ItemCount)
        {
            freedBytes = Math.Max(0, before.SizeBytes - after.SizeBytes);
            call.Changes.AddIrreversible(
                RecycleBinItemId,
                $"Recycle Bin count decreased by {before.ItemCount - after.ItemCount}; estimated {freedBytes} bytes removed."
            );
        }
        else if (succeeded && after is null)
            call.Changes.AddIrreversible(
                RecycleBinItemId,
                "Windows reported emptying the Recycle Bin."
            );

        if (!succeeded)
            RecordFailure(
                call,
                RecycleBinItemId,
                "Windows could not empty the Recycle Bin.",
                emptyError
            );
        else if (after is null)
            RecordFailure(
                call,
                RecycleBinItemId,
                "Could not verify that the Recycle Bin was empty.",
                verificationError
            );
        else if (after.ItemCount > 0)
            RecordFailure(
                call,
                RecycleBinItemId,
                "The Recycle Bin was not empty after cleanup.",
                null
            );

        return (freedBytes, succeeded && after is { ItemCount: 0 });
    }

    private static void RecordFailure(OpCall call, string id, string error, int? code)
    {
        const int accessDeniedHresult = unchecked((int)0x80070005);
        call.Logger.LogWarning(
            "Cleanup of {ItemId} did not finish: {Error} ({NativeCode:X8})",
            id,
            error,
            code
        );
        call.Changes.Add(
            id,
            "Remove cleanup content",
            false,
            error: error,
            kind: code is 5 or accessDeniedHresult ? ChangeKind.Refused : ChangeKind.Change,
            nativeErrorCode: code
        );
    }
}
