using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Serialization;

namespace optimizerDuck.Services.History;

/// <summary>
///     Stores what one apply did, one file per item, so the record survives a restart. It is
///     kept outside the revert data: a revert deletes its own file, while what a run did stays
///     readable afterwards.
/// </summary>
public static class ChangeRecordStore
{
    /// <summary>Returns the file this item's most recent apply is recorded in.</summary>
    public static string PathFor(Guid id) => Path.Combine(Shared.HistoryDirectory, $"{id}.json");

    /// <summary>
    ///     Writes a record, replacing the item's previous one. Best effort: a record that cannot
    ///     be written is logged and never changes the outcome of the apply.
    /// </summary>
    public static void TryWrite(ChangeRecord record, ILogger? logger = null)
    {
        try
        {
            var path = PathFor(record.Id);
            Directory.CreateDirectory(Shared.HistoryDirectory);

            // Atomic like the revert files: a torn report is worse than no report. No lock is
            // needed because an item is applied through one command at a time.
            var tempPath = path + ".tmp";
            using (
                var stream = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    useAsync: false
                )
            )
            {
                JsonSerializer.Serialize(stream, record, AppJsonContext.Default.ChangeRecord);
            }

            if (File.Exists(path))
                File.Replace(tempPath, path, destinationBackupFileName: null);
            else
                File.Move(tempPath, path);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(
                ex,
                "Failed to write the change record for {Key}",
                record.OptimizationKey
            );
        }
    }

    /// <summary>
    ///     Reads the record of the item's last apply, or <see langword="null" /> when there is
    ///     none or it cannot be read. An unreadable record is reported as no record, never as an
    ///     empty run.
    /// </summary>
    public static ChangeRecord? TryRead(Guid id, ILogger? logger = null)
    {
        try
        {
            var path = PathFor(id);
            if (!File.Exists(path))
                return null;

            using var stream = File.OpenRead(path);
            var record = JsonSerializer.Deserialize(stream, AppJsonContext.Default.ChangeRecord);
            return
                record?.Steps is not null
                && record.Id == id
                && record.Steps.All(step => step is not null)
                ? record
                : null;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Failed to read the change record for {Id}", id);
            return null;
        }
    }
}
