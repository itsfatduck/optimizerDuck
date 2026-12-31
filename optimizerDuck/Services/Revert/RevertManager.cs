using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Domain.UI;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Services.Revert;

/// <summary>
///     Atomic, file-based persistence of revert data: one JSON file per applied item, written
///     through a temporary file and a replace so a crash cannot leave a half-written file.
/// </summary>
public class RevertManager(
    ILogger<RevertManager> _logger,
    ShellService _shell,
    PowerPlanService _powerPlans,
    TimeProvider _time
)
{
    private const int SchemaVersion = 1;

    private static readonly Lazy<Dictionary<string, Func<JsonObject, IRevertStep>>> _stepRegistry =
        new(BuildStepRegistry);

    // Tests can restore simulated devices through the same persisted steps as a real run.
    internal IReadOnlyDictionary<string, Func<JsonObject, IRevertStep>>? StepReaders
    {
        private get;
        init;
    }

    /// <summary>
    ///     Persists the revert steps of a <see cref="ChangeSet"/>. Every change that carries
    ///     compensation is appended as a new entry with a fresh index; entries are never deduped or
    ///     reused, and reverting an extra entry is harmless because revert runs last in, first out.
    /// </summary>
    public Task SaveRevertDataAsync(
        ChangeSet changes,
        Guid id,
        string name,
        CancellationToken cancellationToken = default
    ) =>
        AppendStepsAsync(
            id,
            name,
            changes
                .Changes.OrderBy(c => c.Index)
                .Where(c => c.Revert != null)
                .Select(c => c.Revert!)
                .ToList(),
            changes.OptionBatch,
            cancellationToken
        );

    /// <summary>Reverts the optimization using its persisted revert steps.</summary>
    public async Task<RevertResult> RevertAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        using var operation = OperationLifetime.Shared.Enter(cancellationToken);
        return await RevertSubjectLock
            .RunAsync(
                optimization.Id,
                () => RevertCoreAsync(optimization, progress, operation.Token),
                operation.Token
            )
            .ConfigureAwait(false);
    }

    private async Task<RevertResult> RevertCoreAsync(
        IOptimization optimization,
        IProgress<ProcessingProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        var id = optimization.Id;
        var path = GetFilePath(id);
        var data = await LoadAsync(path, _logger).ConfigureAwait(false);
        var steps = data?.Steps.OfType<RevertStepData>().OrderByDescending(s => s.Index).ToList()
            ?? [];
        if (steps.Count == 0)
        {
            var unreadable = File.Exists(path) ? path : FindParkedFile(path);
            if (unreadable is not null)
                return new RevertResult
                {
                    Success = false,
                    Message = Loc.Instance[
                        "Revert.Error.UnreadableData",
                        optimization.Name,
                        unreadable
                    ],
                };

            return new RevertResult
            {
                Success = false,
                Message = Loc.Instance["Revert.Error.NoDataFound", optimization.Name],
            };
        }

        var result = new RevertResult();
        var failedSteps = result.FailedSteps;
        var pending = new Dictionary<int, (RevertStepData Entry, IRevertStep Step)>();
        var allStepsFailed = true;
        var cleanupFailed = false;
        var total = steps.Count;
        for (var i = 0; i < total; i++)
        {
            var entry = steps[i];
            var step = DeserializeStep(entry.Type, entry.Data)
                ?? new CorruptedStep(entry.Type, entry.Data);
            if (cancellationToken.IsCancellationRequested)
            {
                if (result.ModifiedSystem)
                    throw new RevertCancelledAfterMutationException(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }
            var remaining = total - i;
            progress?.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance[
                        "Optimization.Revert.ExecutingStep",
                        remaining,
                        total,
                        step.Type
                    ],
                    Value = remaining,
                    Total = total,
                }
            );

            var context = new RevertContext
            {
                Shell = _shell,
                PowerPlans = _powerPlans,
                Logger = _logger,
            };
            var verified = false;
            try
            {
                if (pending.Values.Any(later => RevertOrder.Overlaps(step, later.Step)))
                    throw new StepExecutionException(
                        Loc.Instance["Revert.Error.PendingStep"],
                        null
                    );

                if (!await step.ExecuteAsync(context, _logger).ConfigureAwait(false))
                    throw new Exception(Loc.Instance["Revert.Error.StepFailed"]);
                verified = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Revert step {StepType} failed for {Optimization}",
                    step.Type,
                    optimization.OptimizationKey
                );

                var stepEx = ex as StepExecutionException;
                // Legacy files have no entry identity. Persist one before exposing a delayed retry.
                if (entry.EntryId is null)
                {
                    entry.EntryId = Guid.NewGuid();
                    try
                    {
                        await PersistProgressAsync(id, data!).ConfigureAwait(false);
                    }
                    catch (Exception writeError)
                    {
                        entry.EntryId = null;
                        cleanupFailed = true;
                        _logger.LogError(
                            writeError,
                            "Could not identify failed revert step for {Id}",
                            id
                        );
                    }
                }
                pending.Add(entry.Index, (entry, step));
                failedSteps.Add(
                    new Change
                    {
                        Index = entry.Index,
                        Name = step.Type,
                        Description = step.Description,
                        Ok = false,
                        Error = stepEx?.Message ?? ex.Message,
                        ErrorDetail = stepEx?.ErrorDetail,
                        Retry = entry.EntryId.HasValue
                            ? call =>
                                RevertSubjectLock.RunAsync(
                                    id,
                                    () =>
                                        RetryStepAsync(
                                            id,
                                            entry.Index,
                                            pending,
                                            context with
                                            {
                                                Changes = call.Changes,
                                            },
                                            call.CancellationToken
                                        ),
                                    call.CancellationToken
                                )
                            : null,
                    }
                );
                continue;
            }
            finally
            {
                result.RecordAttempt(context.Changes, attempt: 1, verified);
            }

            allStepsFailed = false;
            try
            {
                await PruneEntryAsync(id, data!, entry).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not checkpoint revert progress for {Id}", id);
                cleanupFailed = true;
                // Retrying individual steps cannot finish the interrupted journal pass.
                failedSteps.Add(
                    new Change
                    {
                        Index = entry.Index,
                        Name = optimization.Name,
                        Description = optimization.OptimizationKey,
                        Error = Loc.Instance["Optimization.Revert.Error.Failed", optimization.Name],
                        ErrorDetail = ex.Message,
                        Ok = false,
                    }
                );
                break;
            }
        }

        result.Success = failedSteps.Count == 0 && !cleanupFailed;
        result.AllStepsFailed = allStepsFailed;
        result.CleanupFailed = cleanupFailed;
        result.Message =
            allStepsFailed || cleanupFailed
                ? Loc.Instance["Optimization.Revert.Error.Failed", optimization.Name]
            : failedSteps.Count > 0
                ? Loc.Instance[
                    "Optimization.Revert.Error.FailedWithSteps",
                    optimization.Name,
                    failedSteps.Count
                ]
            : Loc.Instance["Optimization.Revert.Success", optimization.Name];
        return result;
    }

    /// <summary>
    ///     Appends a recovered revert step (e.g. after a successful retry) as
    ///     a new entry. Never overwrites: with compact indexes the original
    ///     sequence number no longer addresses an empty slot, so writing into
    ///     it would destroy an unrelated entry. Revert runs LIFO, so the
    ///     newest backup is undone first and the original backup still
    ///     restores the true original state.
    /// </summary>
    public Task AppendRevertStepAsync(
        Guid id,
        string name,
        IRevertStep step,
        CancellationToken cancellationToken = default
    ) => AppendRevertStepAsync(id, name, step, null, cancellationToken);

    internal Task AppendRevertStepAsync(
        Guid id,
        string name,
        IRevertStep step,
        AppliedOptionBatch? optionBatch,
        CancellationToken cancellationToken
    ) => AppendStepsAsync(id, name, [step], optionBatch, cancellationToken);

    private Task AppendStepsAsync(
        Guid id,
        string name,
        IReadOnlyList<IRevertStep> incoming,
        AppliedOptionBatch? optionBatch,
        CancellationToken cancellationToken
    )
    {
        if (incoming.Count == 0)
            return Task.CompletedTask;

        return RevertSubjectLock.RunAsync(
            id,
            async () =>
            {
                var path = GetFilePath(id);
                var data = await LoadForWriteAsync(path).ConfigureAwait(false)
                    ?? new RevertData
                    {
                        OptimizationId = id,
                        AppliedAt = _time.GetLocalNow().DateTime,
                    };
                data.OptimizationName = name;
                var merged = data.Steps.ToList();
                var index = Math.Max(
                    merged.Count,
                    merged.OfType<RevertStepData>().Select(s => s.Index).DefaultIfEmpty().Max()
                );
                if (index > int.MaxValue - incoming.Count)
                {
                    index = 0;
                    foreach (var entry in merged.OfType<RevertStepData>().OrderBy(s => s.Index))
                        entry.Index = ++index;
                }

                foreach (var step in incoming)
                    merged.Add(
                        new RevertStepData
                        {
                            Index = checked(++index),
                            EntryId = Guid.NewGuid(),
                            OptionBatch = optionBatch,
                            Type = step.Type,
                            Data = step.ToData(),
                        }
                    );
                data.Steps = merged.ToArray();
                await WriteJsonAtomicAsync(path, data, CancellationToken.None)
                    .ConfigureAwait(false);
            },
            cancellationToken
        );
    }

    private async Task<OpResult> RetryStepAsync(
        Guid id,
        int index,
        IReadOnlyDictionary<int, (RevertStepData Entry, IRevertStep Step)> pending,
        RevertContext context,
        CancellationToken cancellationToken
    )
    {
        var data = await LoadAsync(GetFilePath(id), _logger).ConfigureAwait(false);
        var entry = data?.Steps.OfType<RevertStepData>().SingleOrDefault(s => s.Index == index);
        if (data is null || entry is null || !FromThisPass(entry))
            return OpResult.Fail(Loc.Instance["Revert.Error.StepFailed"]);

        var step = pending[index].Step;
        foreach (var later in data.Steps.OfType<RevertStepData>().Where(s => s.Index > index))
        {
            if (!FromThisPass(later))
                return OpResult.Fail(Loc.Instance["Revert.Error.StepFailed"]);
            if (RevertOrder.Overlaps(step, pending[later.Index].Step))
                return OpResult.Fail(Loc.Instance["Revert.Error.PendingStep"]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!await step.ExecuteAsync(context, _logger).ConfigureAwait(false))
            return OpResult.Fail(Loc.Instance["Revert.Error.StepFailed"]);
        await PruneEntryAsync(id, data, entry).ConfigureAwait(false);
        return OpResult.Success();

        bool FromThisPass(RevertStepData current) =>
            current.EntryId.HasValue
            && pending.TryGetValue(current.Index, out var original)
            && current.EntryId == original.Entry.EntryId
            && current.Type == original.Entry.Type
            && JsonNode.DeepEquals(current.Data, original.Entry.Data);
    }

    private static async Task PruneEntryAsync(Guid id, RevertData data, RevertStepData entry)
    {
        var slot = Array.IndexOf(data.Steps, entry);
        data.Steps[slot] = null;
        try
        {
            await PersistProgressAsync(id, data).ConfigureAwait(false);
        }
        catch
        {
            data.Steps[slot] = entry;
            throw;
        }
    }

    private static async Task PersistProgressAsync(Guid id, RevertData data)
    {
        if (data.Steps.All(s => s == null))
            File.Delete(GetFilePath(id));
        else
            await WriteJsonAtomicAsync(GetFilePath(id), data).ConfigureAwait(false);
    }

    /// <summary>
    ///     Whether the item has revert data at all, readable or not. A file that exists but
    ///     cannot be parsed still means the item was applied once, so it is never presented as
    ///     untouched, and neither is a file that was parked after a failed read.
    /// </summary>
    public static Task<bool> IsAppliedAsync(Guid id)
    {
        var path = GetFilePath(id);
        return Task.FromResult(File.Exists(path) || FindParkedFile(path) is not null);
    }

    /// <summary>
    ///     Snapshots all optimization IDs that currently have either live revert JSON or a parked
    ///     unreadable backup in <see cref="Shared.RevertDirectory" /> using a single directory scan.
    /// </summary>
    internal static HashSet<Guid> SnapshotAppliedIds()
    {
        var ids = new HashSet<Guid>();
        if (!Directory.Exists(Shared.RevertDirectory))
            return ids;

        foreach (var file in Directory.EnumerateFiles(Shared.RevertDirectory))
        {
            var name = Path.GetFileName(file).AsSpan();
            if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                if (Guid.TryParse(name[..^5], out var id))
                    ids.Add(id);
                continue;
            }

            const string unreadableMarker = ".json.unreadable-";
            var markerIdx = name.IndexOf(unreadableMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIdx > 0 && Guid.TryParse(name[..markerIdx], out var parkedId))
                ids.Add(parkedId);
        }

        return ids;
    }

    public static async Task<RevertData?> GetRevertDataAsync(Guid id)
    {
        return await LoadAsync(GetFilePath(id)).ConfigureAwait(false);
    }

    public static async Task ClearAllRevertDataAsync(ILogger logger)
    {
        using var operation = OperationLifetime.Shared.Enter();
        var snapshots = new List<(Guid Id, string Path, byte[] Digest)>();
        foreach (var id in SnapshotAppliedIds().Order())
        {
            var path = GetFilePath(id);
            var parked = Directory.GetFiles(
                Shared.RevertDirectory,
                Path.GetFileName(path) + ".unreadable-*"
            );
            foreach (var file in parked.Prepend(path))
            {
                if (await GetDigestAsync(file).ConfigureAwait(false) is { } digest)
                    snapshots.Add((id, file, digest));
            }
        }

        foreach (var (id, path, digest) in snapshots)
            await RevertSubjectLock
                .RunAsync(
                    id,
                    async () =>
                    {
                        var current = await GetDigestAsync(path).ConfigureAwait(false);
                        if (current == null)
                            return;
                        if (current.AsSpan().SequenceEqual(digest))
                            File.Delete(path);
                        else
                            logger.LogWarning(
                                "Retained revert file changed during clear: {Path}",
                                path
                            );
                    },
                    operation.Token
                )
                .ConfigureAwait(false);
    }

    internal static Task<byte[]?> GetRevertDigestAsync(Guid id) => GetDigestAsync(GetFilePath(id));

    internal async Task<bool> RemoveIfUnchangedAsync(Guid id, byte[]? expected)
    {
        using var operation = OperationLifetime.Shared.Enter();
        return await RevertSubjectLock
            .RunAsync(
                id,
                async () =>
                {
                    var current = await GetRevertDigestAsync(id).ConfigureAwait(false);
                    if (current is null)
                        return true;
                    if (expected is null || !current.AsSpan().SequenceEqual(expected))
                        return false;
                    await RemoveRevertDataAsync(id).ConfigureAwait(false);
                    return true;
                },
                operation.Token
            )
            .ConfigureAwait(false);
    }

    private static async Task<byte[]?> GetDigestAsync(string path)
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                4096,
                useAsync: true
            );
            return await SHA256.HashDataAsync(stream).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Loads revert data for a write. The loader returns null both for "no file" and for
    ///     "cannot be read"; only the second case has something to preserve, and the write that
    ///     follows would replace the last copy of a backup, so it is parked first.
    /// </summary>
    private async Task<RevertData?> LoadForWriteAsync(string filePath)
    {
        var loaded = await ReadFileAsync(filePath, _logger).ConfigureAwait(false);
        if (loaded is not null || !File.Exists(filePath))
            return loaded;

        var parkedPath = ParkUnreadable(filePath);
        _logger.LogWarning(
            "Revert data at {Path} could not be read; kept as {Parked}",
            filePath,
            parkedPath
        );
        return null;
    }

    /// <summary>
    ///     The newest parked copy of an unreadable revert file, or null when there is none.
    /// </summary>
    private static string? FindParkedFile(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            return null;

        var matches = Directory.GetFiles(directory, Path.GetFileName(path) + ".unreadable-*");
        if (matches.Length == 0)
            return null;

        return matches.OrderBy(static m => m, StringComparer.Ordinal).Last();
    }

    /// <summary>
    ///     Moves an unreadable revert file aside, keeping its bytes, and returns the new path.
    /// </summary>
    private string ParkUnreadable(string path)
    {
        var stamp = _time.GetUtcNow().ToString("yyyyMMddHHmmss");
        var parked = $"{path}.unreadable-{stamp}";

        var attempt = 1;
        while (File.Exists(parked))
            parked = $"{path}.unreadable-{stamp}-{attempt++}";

        File.Move(path, parked);
        return parked;
    }

    internal static void CheckWriteTarget(Guid id)
    {
        try
        {
            Directory.CreateDirectory(Shared.RevertDirectory);
            var path = GetFilePath(id);
            // File.Replace must be able to delete the destination and preserve its ACL.
            const FileSystemRights replace =
                FileSystemRights.Read | FileSystemRights.Synchronize | FileSystemRights.Delete;
            var exists = CanOpen(path, replace, temporary: false);
            var temp = path + ".tmp";
            var rights = replace | FileSystemRights.Write;
            if (exists)
                rights |= FileSystemRights.ChangePermissions;
            if (!CanOpen(temp, rights, temporary: true))
            {
                using var probe = new FileInfo(temp).Create(
                    FileMode.CreateNew,
                    rights,
                    FileShare.None,
                    1,
                    FileOptions.DeleteOnClose,
                    null
                );
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(Loc.Instance["Revert.Error.CannotSave"], ex);
        }

        static bool CanOpen(string file, FileSystemRights rights, bool temporary)
        {
            try
            {
                var blocked =
                    FileAttributes.Directory
                    | FileAttributes.ReadOnly
                    | FileAttributes.ReparsePoint;
                if (temporary)
                    blocked |= FileAttributes.Hidden | FileAttributes.System;
                if ((File.GetAttributes(file) & blocked) != 0)
                    throw new UnauthorizedAccessException(file);

                using var handle = new FileInfo(file).Create(
                    FileMode.Open,
                    rights,
                    temporary ? FileShare.None : FileShare.Read | FileShare.Delete,
                    1,
                    FileOptions.None,
                    null
                );
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
        }
    }

    private static string GetFilePath(Guid id)
    {
        return Path.Combine(Shared.RevertDirectory, $"{id}.json");
    }

    private static async Task<RevertData?> LoadAsync(string path, ILogger? logger = null)
    {
        try
        {
            return await ReadFileAsync(path, logger).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCorruptRevertFile(logger, path, ex);
            return null;
        }
    }

    private static async Task<RevertData?> ReadFileAsync(string path, ILogger? logger)
    {
        try
        {
            // Validate the file is within the expected revert directory
            // (path traversal guard) before touching disk.
            var revertDir = Path.GetFullPath(Shared.RevertDirectory)
                .TrimEnd(Path.DirectorySeparatorChar);
            var resolvedPath = Path.GetFullPath(path);
            if (
                !resolvedPath.StartsWith(
                    revertDir + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                LogCorruptRevertFile(
                    logger,
                    path,
                    new InvalidOperationException("Revert file path outside expected directory")
                );
                return null;
            }

            for (var i = 0; i < 3; i++)
            {
                try
                {
                    await using var stream = new FileStream(
                        resolvedPath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read | FileShare.Delete,
                        4096,
                        useAsync: true
                    );
                    if (stream.Length == 0)
                        return null;

                    var data = await JsonSerializer
                        .DeserializeAsync(stream, AppJsonContext.Default.RevertData)
                        .ConfigureAwait(false);
                    if (data == null)
                        return null;

                    if (
                        data.OptimizationId != Guid.Empty
                        && (
                            !Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var subject)
                            || data.OptimizationId != subject
                        )
                    )
                        throw new JsonException("Revert data belongs to a different subject");

                    if (data.SchemaVersion != SchemaVersion)
                    {
                        LogCorruptRevertFile(
                            logger,
                            path,
                            new InvalidOperationException(
                                $"Unsupported schema version {data.SchemaVersion} (expected {SchemaVersion})"
                            )
                        );
                        return null;
                    }

                    // A payload with no step array is unreadable rather than empty, so it is
                    // reported as corrupt and parked before any new write.
                    if (data.Steps is null)
                    {
                        LogCorruptRevertFile(
                            logger,
                            path,
                            new InvalidOperationException("Revert data carries no step array")
                        );
                        return null;
                    }

                    var indexes = new HashSet<int>();
                    var identities = new HashSet<Guid>();
                    foreach (var entry in data.Steps.OfType<RevertStepData>())
                    {
                        if (
                            string.IsNullOrEmpty(entry.Type)
                            || entry.Data == null
                            || entry.Index <= 0
                            || !indexes.Add(entry.Index)
                            || (
                                entry.EntryId is Guid identity
                                && (identity == Guid.Empty || !identities.Add(identity))
                            )
                        )
                            throw new JsonException("Ambiguous revert step identity");
                    }
                    return data;
                }
                catch (Exception ex)
                    when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return null;
                }
                catch (IOException) when (i < 2)
                {
                    await Task.Delay(50).ConfigureAwait(false);
                }
            }
            return null;
        }
        catch (JsonException ex)
        {
            LogCorruptRevertFile(logger, path, ex);
            return null;
        }
    }

    private static void LogCorruptRevertFile(ILogger? logger, string path, Exception ex)
    {
        if (logger != null)
        {
            logger.LogWarning(
                ex,
                "Corrupt or invalid revert file {Path}: {Message}",
                path,
                ex.Message
            );
        }
        else
        {
            Serilog
                .Log.ForContext<RevertManager>()
                .Warning(ex, "Corrupt or invalid revert file {Path}: {Message}", path, ex.Message);
        }
    }

    public void RemoveRevertData(Guid id, string? name = null) =>
        RemoveRevertDataAsync(id, name).GetAwaiter().GetResult();

    public Task RemoveRevertDataAsync(Guid id, string? name = null) =>
        RevertSubjectLock.RunAsync(
            id,
            () =>
            {
                var path = GetFilePath(id);
                if (Directory.Exists(Shared.RevertDirectory))
                    File.Delete(path);
                _logger.LogInformation("Removed revert data for {Name}", name ?? id.ToString());
                return Task.CompletedTask;
            },
            CancellationToken.None
        );

    private static async Task WriteJsonAtomicAsync(
        string path,
        RevertData data,
        CancellationToken cancellationToken = default
    )
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = path + ".tmp";
        try
        {
            await using (
                var stream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough | FileOptions.Asynchronous
                )
            )
            {
                await JsonSerializer
                    .SerializeAsync(
                        stream,
                        data,
                        AppJsonContext.Default.RevertData,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(path))
                File.Replace(tempPath, path, destinationBackupFileName: null);
            else
                File.Move(tempPath, path);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup
                }
            }
            throw;
        }
    }

    /// <summary>
    ///     Deletes stale <c>.tmp</c> files left by crashes between temp-write
    ///     and replace. Called once at startup; never touches live <c>.json</c> files.
    /// </summary>
    public static void RemoveOrphanedTempFiles(ILogger? logger = null)
    {
        if (!Directory.Exists(Shared.RevertDirectory))
            return;
        foreach (var tmp in Directory.GetFiles(Shared.RevertDirectory, "*.tmp"))
        {
            try
            {
                if (
                    !Guid.TryParseExact(Path.GetFileName(tmp).Split('.')[0], "D", out var id)
                    || !Path.GetFileName(tmp)
                        .Equals($"{id}.json.tmp", StringComparison.OrdinalIgnoreCase)
                )
                    continue;
                RevertSubjectLock
                    .RunAsync(
                        id,
                        () =>
                        {
                            File.Delete(tmp);
                            return Task.CompletedTask;
                        },
                        CancellationToken.None
                    )
                    .GetAwaiter()
                    .GetResult();
                logger?.LogInformation("Removed orphaned revert temp file {Path}", tmp);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to remove orphaned temp file {Path}", tmp);
            }
        }
    }

    private static Dictionary<string, Func<JsonObject, IRevertStep>> BuildStepRegistry()
    {
        var dict = new Dictionary<string, Func<JsonObject, IRevertStep>>();
        foreach (var type in ReflectionHelper.FindImplementationsInLoadedAssemblies<IRevertStep>())
        {
            if (type.IsAbstract || type.IsInterface || type == typeof(CorruptedStep))
                continue;

            if (type.GetConstructor(Type.EmptyTypes) == null)
                continue;

            var method = type.GetMethod("FromData", BindingFlags.Static | BindingFlags.Public);
            if (method == null)
                continue;

            try
            {
                var instance = (IRevertStep)Activator.CreateInstance(type)!;
                dict[instance.Type] = data => (IRevertStep)method.Invoke(null, [data])!;
            }
            catch (Exception ex)
            {
                Serilog
                    .Log.ForContext<RevertManager>()
                    .Warning(
                        ex,
                        "Failed to register revert step {Type}: {Message}",
                        type.FullName,
                        ex.Message
                    );
            }
        }

        return dict;
    }

    private IRevertStep? DeserializeStep(string type, JsonNode? data)
    {
        if (data is not JsonObject obj)
            return null;
        if (!(StepReaders ?? _stepRegistry.Value).TryGetValue(type, out var factory))
        {
            _logger.LogWarning("Unknown revert step type: {Type}", type);
            return null;
        }

        try
        {
            return factory(obj);
        }
        catch (Exception ex)
        {
            // A registered type whose payload cannot be read is as unloadable as an unknown one:
            // the caller substitutes a placeholder, so the rest of the file still reverts.
            var inner = (ex as TargetInvocationException)?.InnerException ?? ex;
            _logger.LogWarning(
                inner,
                "Revert step of type {Type} could not be read from its stored payload",
                type
            );
            return null;
        }
    }

    /// <summary>
    ///     Placeholder for persisted data whose step type is not registered
    ///     (downgrade, removed plugin). Fails loudly at revert time instead
    ///     of vanishing silently, and round-trips the raw payload so a
    ///     future version can still read it.
    /// </summary>
    private sealed class CorruptedStep(string rawType, JsonObject rawData) : IRevertStep
    {
        public string Type => rawType;

        public string Description =>
            ServiceStrings.Format(ServiceStrings.RevertDataUnloadableDescription, rawType);

        public Task<bool> ExecuteAsync(RevertContext _, ILogger logger)
        {
            throw new StepExecutionException(
                ServiceStrings.Format(ServiceStrings.RevertDataUnknownType, rawType),
                null
            );
        }

        public JsonObject ToData()
        {
            return rawData.DeepClone().AsObject();
        }
    }
}
