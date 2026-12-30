using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace optimizerDuck.Services.UI;

internal static partial class DiskCleanupTree
{
    private const FileAttributes Excluded =
        FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System;

    private const int DirectoryNotEmpty = 145;
    private const uint VolumeNameNt = 2;

    private static readonly EnumerationOptions Children = new()
    {
        AttributesToSkip = Excluded,
        IgnoreInaccessible = false,
    };

    internal readonly record struct Metrics(
        long Size,
        long Count,
        long RemovedDirectories,
        int Failures,
        int? FirstError
    );

    internal static Metrics Process(
        string path,
        string itemId,
        string tempDirectory,
        bool delete,
        CancellationToken token = default
    )
    {
        var root = GetCleanupRoot(path, out var rootError);
        if (root is null)
            return rootError is { } code ? new Metrics(0, 0, 0, 1, code) : default;

        // TEMP can use an 8.3 alias. Compare the names Windows resolves for both directories.
        using var temp = Open(tempDirectory, followLinks: true);
        if (temp.IsInvalid)
            return new Metrics(0, 0, 0, 1, Marshal.GetLastPInvokeError());
        if (GetFinalPath(temp) is not { } tempPath)
            return new Metrics(0, 0, 0, 1, Marshal.GetLastPInvokeError());
        var scratch = Path.Combine(tempPath, ".net");
        if (
            string.Equals(root, scratch, StringComparison.OrdinalIgnoreCase)
            || root.StartsWith(
                scratch + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            )
        )
            return default;

        var thumbnails = itemId == "Thumbnails";
        long size = 0;
        long count = 0;
        long removedDirectories = 0;
        var failures = 0;
        int? firstError = null;
        string? deviceRoot = null;

        void RecordFailure(int error)
        {
            // An entry another process already removed needs no cleanup.
            if (error is 2 or 3)
                return;
            failures++;
            firstError ??= error;
        }

        var pending = new Stack<(string Path, bool Prune)>();
        pending.Push((root, false));
        while (!token.IsCancellationRequested && pending.TryPop(out var next))
        {
            try
            {
                using var directory = Open(next.Path, delete: next.Prune);
                if (directory.IsInvalid)
                {
                    RecordFailure(Marshal.GetLastPInvokeError());
                    continue;
                }

                if (!IsExpected(directory, next.Path, true, root, deviceRoot, out var inspectError))
                {
                    if (inspectError != 0)
                        RecordFailure(inspectError);
                    continue;
                }
                if (next.Prune)
                {
                    // Windows only accepts this disposition for an empty directory.
                    if (MarkForDeletion(directory))
                        removedDirectories++;
                    else
                    {
                        var error = Marshal.GetLastPInvokeError();
                        if (error != DirectoryNotEmpty)
                            RecordFailure(error);
                    }
                    continue;
                }

                if (delete && !thumbnails && next.Path != root)
                    pending.Push((next.Path, true));
                if (!delete && next.Path == root)
                    deviceRoot = GetFinalPath(directory, VolumeNameNt);

                var children = new FileSystemEnumerable<(string FullName, bool IsDirectory)>(
                    next.Path,
                    static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory),
                    Children
                );
                if (thumbnails)
                    children.ShouldIncludePredicate = static (ref FileSystemEntry entry) =>
                        !entry.IsDirectory
                        && entry.FileName.StartsWith(
                            "thumbcache_",
                            StringComparison.OrdinalIgnoreCase
                        );

                foreach (var entry in children)
                {
                    if (token.IsCancellationRequested)
                        break;

                    if (entry.IsDirectory)
                    {
                        if (
                            !string.Equals(
                                entry.FullName,
                                scratch,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                            pending.Push((entry.FullName, false));
                    }
                    else
                    {
                        try
                        {
                            using var file = Open(entry.FullName, delete);
                            if (file.IsInvalid)
                            {
                                RecordFailure(Marshal.GetLastPInvokeError());
                                continue;
                            }

                            if (
                                !IsExpected(
                                    file,
                                    entry.FullName,
                                    false,
                                    root,
                                    deviceRoot,
                                    out var fileInspectError
                                )
                            )
                            {
                                if (fileInspectError != 0)
                                    RecordFailure(fileInspectError);
                                continue;
                            }

                            var bytes = RandomAccess.GetLength(file);
                            if (delete && !MarkForDeletion(file))
                            {
                                RecordFailure(Marshal.GetLastPInvokeError());
                                continue;
                            }

                            size += bytes;
                            count++;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            RecordFailure(ex.HResult & 0xffff);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RecordFailure(ex.HResult & 0xffff);
            }
        }
        return new Metrics(size, count, removedDirectories, failures, firstError);
    }

    private static string? GetCleanupRoot(string path, out int? error)
    {
        error = null;
        if (
            string.IsNullOrWhiteSpace(path)
            || !Path.IsPathFullyQualified(path)
            || path.StartsWith(@"\\.\", StringComparison.Ordinal)
            || path.StartsWith(@"\\?\", StringComparison.Ordinal)
            || path.Split('\\', '/').Any(part => part is "." or "..")
        )
            return null;
        var selected = new DirectoryInfo(path);
        if (selected.Parent is null)
            return null;

        var ancestors = new Stack<DirectoryInfo>();
        for (var current = selected; current is not null; current = current.Parent)
            ancestors.Push(current);
        string? parent = null;
        foreach (var directory in ancestors)
        {
            using var handle = Open(directory.FullName);
            if (handle.IsInvalid)
            {
                var code = Marshal.GetLastPInvokeError();
                if (code is not (2 or 3))
                    error = code;
                return null;
            }

            if (
                (
                    File.GetAttributes(handle)
                    & (FileAttributes.Directory | FileAttributes.ReparsePoint)
                ) != FileAttributes.Directory
            )
                return null;
            var resolved = GetFinalPath(handle);
            if (resolved is null)
            {
                error = Marshal.GetLastPInvokeError();
                return null;
            }

            if (parent is not null && Path.GetDirectoryName(resolved) != parent)
                return null;
            parent = resolved;
        }
        return parent;
    }

    // OPEN_REPARSE_POINT applies to the last component. Check the resolved name as well so a
    // changed ancestor cannot redirect a queued entry. Inspect and delete through the same handle.
    private static bool IsExpected(
        SafeFileHandle handle,
        string path,
        bool isDirectory,
        string root,
        string? deviceRoot,
        out int error
    )
    {
        error = 0;
        var attributes = File.GetAttributes(handle);
        var excluded = path == root ? FileAttributes.ReparsePoint : Excluded;
        if (
            (attributes & excluded) != 0
            || attributes.HasFlag(FileAttributes.Directory) != isDirectory
        )
            return false;

        Span<char> buffer = stackalloc char[512];
        // During a scan, compare the full device path without translating its volume back
        // to a drive letter for every entry. Cleanup always checks the original DOS path.
        if (deviceRoot is not null)
        {
            var devicePath = GetFinalPath(handle, buffer, VolumeNameNt);
            if (
                devicePath.StartsWith(deviceRoot, StringComparison.Ordinal)
                && devicePath[deviceRoot.Length..].SequenceEqual(path.AsSpan(root.Length))
            )
                return true;
        }

        var actual = GetFinalPath(handle, buffer, 0);
        if (actual.IsEmpty)
            error = Marshal.GetLastPInvokeError();
        return actual.SequenceEqual(path);
    }

    private static SafeFileHandle Open(string path, bool delete = false, bool followLinks = false)
    {
        const uint readAttributes = 0x80,
            deleteAccess = 0x10000,
            openExisting = 3;
        const uint backupSemantics = 0x02000000,
            openReparsePoint = 0x00200000;
        return CreateFile(
            Path.TrimEndingDirectorySeparator(path),
            readAttributes | (delete ? deleteAccess : 0),
            FileShare.Read | FileShare.Write,
            IntPtr.Zero,
            openExisting,
            backupSemantics | (followLinks ? 0 : openReparsePoint),
            IntPtr.Zero
        );
    }

    private static string? GetFinalPath(SafeFileHandle handle, uint flags = 0)
    {
        var path = GetFinalPath(handle, stackalloc char[512], flags);
        return path.IsEmpty ? null : new string(path);
    }

    private static unsafe ReadOnlySpan<char> GetFinalPath(
        SafeFileHandle handle,
        Span<char> buffer,
        uint flags
    )
    {
        while (true)
        {
            uint length;
            fixed (char* chars = buffer)
                length = GetFinalPathNameByHandle(handle, chars, (uint)buffer.Length, flags);
            if (length == 0)
                return default;
            if (length < buffer.Length)
                return buffer[..(int)length];
            buffer = new char[length];
        }
    }

    private static bool MarkForDeletion(SafeFileHandle handle)
    {
        const int fileDispositionInfo = 4;
        byte deleteFile = 1;
        return SetFileInformationByHandle(handle, fileDispositionInfo, in deleteFile, sizeof(byte));
    }

    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "CreateFileW",
        StringMarshalling = StringMarshalling.Utf16,
        SetLastError = true
    )]
    private static partial SafeFileHandle CreateFile(
        string path,
        uint access,
        FileShare share,
        IntPtr security,
        uint disposition,
        uint flags,
        IntPtr template
    );

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandle(
        SafeFileHandle handle,
        char* buffer,
        uint size,
        uint flags
    );

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(
        SafeFileHandle handle,
        int infoClass,
        in byte info,
        uint size
    );
}
