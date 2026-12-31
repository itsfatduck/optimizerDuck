using System.Buffers;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;

namespace optimizerDuck.Services.System.Primitives;

/// <summary>
///     Registry reads and writes built on Microsoft.Win32, where every write records the previous
///     value for revert. Stateless and static: callers pass an <see cref="OpCall" /> that receives
///     the recorded changes.
/// </summary>
public static partial class RegistryService
{
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorMoreData = 234;

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "RegQueryValueExW",
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static unsafe partial int RegQueryValueEx(
        SafeRegistryHandle key,
        string name,
        nint reserved,
        out int type,
        byte* data,
        ref int length
    );

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "RegDeleteValueW",
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static partial int RegDeleteValue(SafeRegistryHandle key, string name);

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "RegOpenKeyExW",
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static partial int RegOpenKeyEx(
        nint hive,
        string path,
        int options,
        RegistryRights access,
        out SafeRegistryHandle handle
    );

    [LibraryImport(
        "advapi32.dll",
        EntryPoint = "RegCreateKeyExW",
        StringMarshalling = StringMarshalling.Utf16
    )]
    private static partial int RegCreateKeyEx(
        SafeRegistryHandle parent,
        string keyName,
        int reserved,
        nint keyClass,
        int options,
        RegistryRights access,
        nint securityAttributes,
        out SafeRegistryHandle handle,
        out int disposition
    );

    private static readonly Dictionary<string, RegistryKey> RootKeysMap = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["HKLM"] = Registry.LocalMachine,
        ["HKLM:"] = Registry.LocalMachine,
        ["HKEY_LOCAL_MACHINE"] = Registry.LocalMachine,
        ["HKCU"] = Registry.CurrentUser,
        ["HKCU:"] = Registry.CurrentUser,
        ["HKEY_CURRENT_USER"] = Registry.CurrentUser,
        ["HKCR"] = Registry.ClassesRoot,
        ["HKCR:"] = Registry.ClassesRoot,
        ["HKEY_CLASSES_ROOT"] = Registry.ClassesRoot,
        ["HKU"] = Registry.Users,
        ["HKU:"] = Registry.Users,
        ["HKEY_USERS"] = Registry.Users,
        ["HKCC"] = Registry.CurrentConfig,
        ["HKCC:"] = Registry.CurrentConfig,
        ["HKEY_CURRENT_CONFIG"] = Registry.CurrentConfig,
    };

    private static bool TryParsePath(
        string fullPath,
        ILogger? logger,
        [NotNullWhen(true)] out RegistryKey? rootKey,
        [NotNullWhen(true)] out string? subPath
    )
    {
        rootKey = null;
        subPath = null;

        if (string.IsNullOrWhiteSpace(fullPath) || fullPath.Contains('\0'))
        {
            logger?.LogError("Invalid registry path");
            return false;
        }

        var pathSpan = fullPath.AsSpan();
        var idx = pathSpan.IndexOf('\\');
        var rootToken = (idx > 0 ? pathSpan[..idx] : pathSpan).ToString();

        if (!RootKeysMap.TryGetValue(rootToken, out rootKey))
        {
            logger?.LogError("Unknown root key: {RootToken}", rootToken);
            return false;
        }

        var path = idx > 0 ? pathSpan[(idx + 1)..].Trim('\\') : default;
        if (path.Length > 255)
        {
            foreach (var part in path.Split('\\'))
                if (path[part].Length > 255)
                {
                    logger?.LogError("Registry key name exceeds 255 characters");
                    return false;
                }
        }

        subPath = path.Contains(@"\\", StringComparison.Ordinal)
            ? string.Join('\\', path.ToString().Split('\\', StringSplitOptions.RemoveEmptyEntries))
            : path.ToString();
        return true;
    }

    internal static string? CanonicalPath(string path) =>
        TryParsePath(path, null, out var root, out var subPath)
            ? subPath.Length == 0
                ? root.Name
                : $@"{root.Name}\{subPath}"
            : null;

    private static RegistryHive GetHive(RegistryKey root) =>
        root.Name switch
        {
            "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
            "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKEY_USERS" => RegistryHive.Users,
            "HKEY_CURRENT_CONFIG" => RegistryHive.CurrentConfig,
            _ => throw new ArgumentException("Expected a registry root.", nameof(root)),
        };

    // OpenSubKey also returns null for native errors other than a missing key.
    private static RegistryKey? OpenExisting(
        RegistryKey root,
        string path,
        RegistryRights access = RegistryRights.ReadKey
    )
    {
        if (path.Length == 0)
        {
            var permission =
                (access & RegistryRights.SetValue) != 0
                    ? RegistryKeyPermissionCheck.ReadWriteSubTree
                    : RegistryKeyPermissionCheck.Default;
            return root.OpenSubKey(path, permission, access)
                ?? throw new IOException($"Cannot open {root.Name}.");
        }

        var status = RegOpenKeyEx((nint)GetHive(root), path, 0, access, out var handle);
        if (status == 0)
            return RegistryKey.FromHandle(handle);

        handle.Dispose();
        if (status is ErrorFileNotFound or ErrorPathNotFound)
            return null;
        if (status == ErrorAccessDenied)
            throw new SecurityException(new Win32Exception(status).Message);
        throw RegistryError(status);
    }

    private static RegistryKey? OpenKey(
        RegistryItem item,
        ILogger? logger,
        out string? error,
        out string? errorDetail,
        bool writable = false,
        List<string>? createdSubKeys = null
    )
    {
        error = null;
        errorDetail = null;
        if (!TryParsePath(item.Path, logger, out var rootKey, out var subPath))
        {
            error = $"Failed to parse registry path: {item.Path}.";
            return null;
        }

        try
        {
            var access = writable
                ? RegistryRights.ReadKey | RegistryRights.SetValue
                : RegistryRights.ReadKey;
            var key = OpenExisting(rootKey, subPath, access);
            if (key is null && createdSubKeys is not null)
                return CreateSubKeyTrack(rootKey, subPath, createdSubKeys, logger);

            return key;
        }
        catch (SecurityException ex)
        {
            var path = $"{rootKey.Name}\\{subPath}";
            error = ServiceStrings.RegistryErrorAccessDeniedProtectedHive;
            errorDetail = ex.ToString();
            logger?.LogError(ex, "Access denied (protected hive): {Path}", path);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            var path = $"{rootKey.Name}\\{subPath}";
            error = ServiceStrings.RegistryErrorUnauthorizedAccess;
            errorDetail = ex.ToString();
            logger?.LogError(ex, "Unauthorized access: {Path}", path);
            return null;
        }
        catch (Exception ex)
        {
            var path = $"{rootKey.Name}\\{subPath}";
            error = ServiceStrings.RegistryErrorCreateOrOpenSubkeyFailed;
            errorDetail = ex.ToString();
            logger?.LogError(ex, "Failed to create/open subkey: {Path}", path);
            return null;
        }
    }

    private static OpResult? WithWritableKey(
        RegistryItem item,
        Func<RegistryKey, OpResult> action,
        ILogger? logger,
        out string? error,
        out string? errorDetail,
        List<string>? createdSubKeys = null
    )
    {
        using var key = OpenKey(item, logger, out error, out errorDetail, true, createdSubKeys);
        return key is null ? null : action(key);
    }

    private static string NormalizeValueName(string? name)
    {
        return name ?? string.Empty;
    }

    /// <summary>Determines whether the specified registry key path exists.</summary>
    /// <param name="item">The registry path to check.</param>
    /// <param name="logger">Optional logger; <see langword="null" /> means silent.</param>
    /// <returns>
    ///     <see langword="true" /> if the key exists; otherwise, <see langword="false" />.
    /// </returns>
    /// <remarks>
    ///     A failed query (access denied, unknown root) is reported as "does not exist". Use
    ///     <see cref="TryKeyExists" /> when that distinction matters.
    /// </remarks>
    public static bool KeyExists(RegistryItem item, ILogger? logger = null)
    {
        return TryKeyExists(item, out var exists, logger) && exists;
    }

    /// <summary>
    ///     Determines whether the specified registry key exists, distinguishing an absent key
    ///     from a failed query.
    /// </summary>
    /// <param name="exists">
    ///     Whether the key exists; only meaningful on <see langword="true" /> return.
    /// </param>
    /// <returns>
    ///     <see langword="false" /> when the query itself failed; absence must not be assumed then.
    /// </returns>
    public static bool TryKeyExists(RegistryItem item, out bool exists, ILogger? logger = null)
    {
        using var key = OpenKey(item, logger, out var error, out _);
        exists = key is not null;
        return error is null;
    }

    /// <summary>
    ///     Reads a raw registry value, distinguishing an absent value from a failed read.
    /// </summary>
    /// <param name="value">
    ///     The raw value, or <see langword="null" /> when absent or unreadable.
    /// </param>
    /// <returns>
    ///     <see langword="false" /> when the read itself failed; a failed read is not "absent".
    /// </returns>
    public static bool TryReadValue(RegistryItem item, out object? value, ILogger? logger = null)
    {
        var read = ReadValue(item, logger);
        value = read.Value;
        return read.State != RegistryReadState.Error;
    }

    internal static RegistryValueRead ReadValue(RegistryItem item, ILogger? logger = null)
    {
        using var key = OpenKey(item, logger, out var openError, out _);
        if (key is null)
            return new(openError is null ? RegistryReadState.Missing : RegistryReadState.Error);

        try
        {
            return ReadValue(key, NormalizeValueName(item.Name));
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to read registry {Path}:{Name}", item.Path, item.Name!);
            return new(RegistryReadState.Error);
        }
    }

    private static unsafe RegistryValueRead ReadValue(RegistryKey key, string name)
    {
        // Query kind and raw data together. RegistryKey.GetValue can hide native errors and
        // normalize malformed data, and separate kind/data reads can observe different writes.
        Span<byte> buffer = stackalloc byte[512];
        var length = buffer.Length;
        var handle = key.Handle;
        int status;
        int type;
        fixed (byte* data = buffer)
            status = RegQueryValueEx(handle, name, 0, out type, data, ref length);

        if (status != ErrorMoreData)
            return DecodeRead(status, type, buffer, length);

        var rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            length = rented.Length;
            fixed (byte* data = rented)
                status = RegQueryValueEx(handle, name, 0, out type, data, ref length);
            return DecodeRead(status, type, rented, length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static RegistryValueRead DecodeRead(
        int status,
        int type,
        ReadOnlySpan<byte> buffer,
        int length
    )
    {
        if (status == ErrorFileNotFound)
            return default;
        if (status != 0)
            throw RegistryError(status);

        var data = buffer[..length];
        var kind = type switch
        {
            0 => RegistryValueKind.None,
            > 0 => (RegistryValueKind)type,
            _ => RegistryValueKind.Unknown,
        };
        object value = kind switch
        {
            RegistryValueKind.DWord when length == sizeof(int) => MemoryMarshal.Read<int>(data),
            RegistryValueKind.QWord when length == sizeof(long) => MemoryMarshal.Read<long>(data),
            RegistryValueKind.Binary or RegistryValueKind.None => data.ToArray(),
            // Like DoNotExpandEnvironmentNames, return REG_EXPAND_SZ verbatim.
            RegistryValueKind.String
            or RegistryValueKind.ExpandString when length % sizeof(char) == 0 => TrimTerminator(
                    MemoryMarshal.Cast<byte, char>(data)
                )
                .ToString(),
            RegistryValueKind.MultiString when length % sizeof(char) == 0 => DecodeMultiString(
                MemoryMarshal.Cast<byte, char>(data)
            ),
            _ => throw new IOException(
                $"Unsupported or malformed registry value (type {type}, {length} bytes)."
            ),
        };
        return new(RegistryReadState.Present, kind, value);
    }

    private static ReadOnlySpan<char> TrimTerminator(ReadOnlySpan<char> text) =>
        !text.IsEmpty && text[^1] == '\0' ? text[..^1] : text;

    private static string[] DecodeMultiString(ReadOnlySpan<char> text)
    {
        text = TrimTerminator(text);
        return text.IsEmpty ? [] : TrimTerminator(text).ToString().Split('\0');
    }

    private static Exception RegistryError(int status) =>
        status == ErrorAccessDenied
            ? new UnauthorizedAccessException(new Win32Exception(status).Message)
            : new Win32Exception(status);

    /// <summary>Reads a registry value and converts it to the specified type.</summary>
    /// <typeparam name="T">The target type to convert the value to.</typeparam>
    /// <param name="item">The registry path and value name to read.</param>
    /// <param name="logger">Optional logger; <see langword="null" /> means silent.</param>
    /// <returns>
    ///     The converted value, or the default of <typeparamref name="T" /> if the value is missing
    ///     or conversion fails.
    /// </returns>
    public static T? Read<T>(RegistryItem item, ILogger? logger = null)
    {
        var read = ReadValue(item, logger);
        if (read.Value is not { } value)
            return default;

        try
        {
            var result = ConvertRegistryValue<T>(value);
            logger?.LogInformation(
                "Read registry {Path}:{Name} = {Value}",
                item.Path,
                item.Name!,
                result
            );
            return result;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to convert registry {Path}:{Name}", item.Path, item.Name!);
            return default;
        }
    }

    /// <summary>Writes a value to the registry, backing up the previous value for revert.</summary>
    /// <param name="call">The call context carrying the change collector and logger.</param>
    /// <param name="item">The registry path, value name, value, and kind to write.</param>
    /// <returns>The operation result, carrying the revert step on success.</returns>
    public static OpResult Write(OpCall call, RegistryItem item) => WriteIf(call, item, null);

    internal static OpResult WriteIf(OpCall call, RegistryItem item, Func<string?>? check)
    {
        ArgumentNullException.ThrowIfNull(call);
        Task<OpResult> Retry(OpCall next) => Task.FromResult(WriteIf(next, item, check));

        if (check?.Invoke() is { } error)
        {
            call.Changes.Add(
                ServiceStrings.RegistryName,
                ServiceStrings.Format(
                    ServiceStrings.RegistryDescriptionWrite,
                    item.Path,
                    item.Name
                ),
                false,
                error: error,
                retry: Retry
            );
            return OpResult.Fail(error, error);
        }

        return WriteCore(call, item, Retry);
    }

    internal static OpResult WriteIfMissing(OpCall call, RegistryItem item) =>
        WriteCore(call, item, null, current =>
            current.State == RegistryReadState.Missing || current.Matches(item.Value, item.Kind)
                ? item.Value
                : null
        );

    internal static OpResult WriteIfUnchanged(
        OpCall call,
        RegistryItem item,
        RegistryValueRead expected
    ) =>
        WriteCore(
            call,
            item,
            null,
            current =>
                current.State == expected.State
                && (
                    current.State == RegistryReadState.Missing
                    || current.Matches(expected.Value, expected.Kind)
                )
                    ? item.Value
                    : null,
            createIfMissing: expected.State == RegistryReadState.Missing
        );

    internal static OpResult WriteStringFlag(
        OpCall call,
        RegistryItem item,
        uint mask,
        bool enabled,
        uint? missing = null
    )
    {
        if (!uint.IsPow2(mask))
            throw new ArgumentOutOfRangeException(nameof(mask));

        string? Update(RegistryValueRead current)
        {
            if (current.StringFlags(missing) is not { } flags)
                return null;
            var updated = enabled ? flags | mask : flags & ~mask;
            return updated == flags && current.Value is string original
                ? original
                : updated.ToString(CultureInfo.InvariantCulture);
        }

        return WriteCore(
            call,
            new RegistryItem(item.Path, item.Name, null, RegistryValueKind.String),
            next => Task.FromResult(WriteStringFlag(next, item, mask, enabled, missing)),
            Update,
            createIfMissing: missing.HasValue,
            flagMask: mask
        );
    }

    private static OpResult WriteCore(
        OpCall call,
        RegistryItem item,
        Func<OpCall, Task<OpResult>>? retry,
        Func<RegistryValueRead, object?>? update = null,
        bool createIfMissing = true,
        uint? flagMask = null
    )
    {
        var name = ServiceStrings.RegistryName;
        var description = ServiceStrings.Format(
            ServiceStrings.RegistryDescriptionWrite,
            item.Path,
            item.Name
        );
        var logger = call.Logger;

        if (item.Value == null && update is null)
        {
            var nullError = $"Value cannot be null when writing {item.Path}:{item.Name}";
            logger.LogError(
                "Value can't be null when writing {Path}:{Name}",
                item.Path,
                item.Name!
            );
            return OpResult.Fail(nullError, nullError);
        }

        var createdSubKeys = new List<string>();
        var facts = new RegistryValueWriteDetail
        {
            Target = item.Path,
            ValueName = item.Name,
            ValueType = item.Kind.ToString(),
            NewValue = DescribeValue(item.Value),
        };

        object? Target(RegistryValueRead current) => update is null ? item.Value : update(current);

        OpResult Skip(RegistryValueRead current)
        {
            logger.LogInformation(
                "Skip write registry {Path}:{Name} (already set)",
                item.Path,
                item.Name!
            );
            call.Changes.AddSkip(
                name,
                description,
                facts with
                {
                    PreviousValue = DescribeValue(current.Value),
                }
            );
            return OpResult.Success();
        }

        var result = WithWritableKey(
            item,
            regKey =>
            {
                try
                {
                    var valueName = NormalizeValueName(item.Name);
                    var current = ReadValue(regKey, valueName);
                    var target = Target(current)
                        ?? throw new IOException(
                            $"Cannot update the current value of {item.Path}:{item.Name}."
                        );

                    facts = facts with { NewValue = DescribeValue(target) };
                    if (current.Matches(target, item.Kind))
                        return Skip(current);

                    facts = facts with { PreviousValue = DescribeValue(current.Value) };

                    regKey.SetValue(valueName, target, item.Kind);

                    var revertStep = new RegistryRevertStep
                    {
                        Action =
                            current.State == RegistryReadState.Present
                                ? RevertAction.RestorePrevious
                                : RevertAction.NoPreviousValue,
                        Path = item.Path,
                        // Empty (not null) identifies a real write to the unnamed value in v1.
                        Name = valueName,
                        Value = current.Value,
                        Kind = current.Kind,
                        FlagMask = current.State == RegistryReadState.Present ? flagMask : null,
                        CreatedSubKeys = createdSubKeys,
                    };

                    logger.LogInformation(
                        "Wrote {Path}:{Name}[{Kind}] = {Value}",
                        item.Path,
                        item.Name!,
                        item.Kind,
                        target
                    );
                    call.Changes.Add(name, description, true, revertStep, detail: facts);
                    return OpResult.Success(revertStep);
                }
                catch (UnauthorizedAccessException)
                {
                    var error = ServiceStrings.CommonErrorAccessDenied;
                    var errorDetail = ServiceStrings.Format(
                        ServiceStrings.RegistryErrorDetailAccessDeniedWrite,
                        item.Path,
                        item.Name
                    );
                    logger.LogError("Access denied writing {Path}:{Name}", item.Path, item.Name!);
                    call.Changes.Add(
                        name,
                        description,
                        false,
                        // Subkeys created before the value write are this run's doing, so a
                        // failure still records how to remove exactly those keys.
                        CreatedKeysRevert(item.Path, createdSubKeys),
                        error,
                        errorDetail,
                        retry,
                        detail: facts
                    );
                    return OpResult.Fail(error, errorDetail);
                }
                catch (Exception ex)
                {
                    var error = ex.Message;
                    var errorDetail = ex.ToString();
                    logger.LogError(
                        ex,
                        "Failed to write registry {Path}:{Name}",
                        item.Path,
                        item.Name!
                    );
                    call.Changes.Add(
                        name,
                        description,
                        false,
                        // Subkeys created before the value write are this run's doing, so a
                        // failure still records how to remove exactly those keys.
                        CreatedKeysRevert(item.Path, createdSubKeys),
                        error,
                        errorDetail,
                        retry,
                        detail: facts
                    );
                    return OpResult.Fail(error, errorDetail);
                }
            },
            logger,
            out var openError,
            out var openErrorDetail,
            createIfMissing ? createdSubKeys : null
        );

        if (result is null)
        {
            if (createdSubKeys.Count == 0 && openError is not null)
            {
                var current = ReadValue(item, logger);
                if (
                    current.State == RegistryReadState.Present
                    && Target(current) is { } target
                    && current.Matches(target, item.Kind)
                )
                {
                    facts = facts with { NewValue = DescribeValue(target) };
                    return Skip(current);
                }
            }

            openError ??= $"Failed to access registry {item.Path}:{item.Name}.";
            call.Changes.Add(
                name,
                description,
                false,
                CreatedKeysRevert(item.Path, createdSubKeys),
                openError,
                openErrorDetail,
                retry,
                detail: facts
            );
            return OpResult.Fail(openError, openErrorDetail);
        }

        return result;
    }

    /// <summary>Deletes a registry value, backing up the current value for revert.</summary>
    /// <param name="call">The call context carrying the change collector and logger.</param>
    /// <param name="item">The registry path and value name to delete.</param>
    /// <returns>The operation result, carrying the revert step on success.</returns>
    public static OpResult DeleteValue(OpCall call, RegistryItem item) =>
        DeleteValue(call, item, requireMatch: false);

    internal static OpResult DeleteValueIfMatches(OpCall call, RegistryItem expected) =>
        DeleteValue(call, expected, requireMatch: true);

    private static OpResult DeleteValue(OpCall call, RegistryItem item, bool requireMatch)
    {
        ArgumentNullException.ThrowIfNull(call);
        var name = ServiceStrings.RegistryName;
        var description = ServiceStrings.Format(
            ServiceStrings.RegistryDescriptionDelete,
            item.Path,
            item.Name ?? "(Default)"
        );
        var logger = call.Logger;
        var facts = new RegistryValueRemoveDetail { Target = item.Path, ValueName = item.Name };

        OpResult AlreadyAbsent()
        {
            logger.LogInformation(
                "Skip delete registry {Path}:{Name} (not found)",
                item.Path,
                item.Name!
            );
            call.Changes.AddNotApplicable(
                name,
                description,
                facts with
                {
                    Reason = RegistryReasonValueAbsent,
                }
            );
            return OpResult.Success();
        }

        var result = WithWritableKey(
            item,
            regKey =>
            {
                try
                {
                    var valueName = NormalizeValueName(item.Name);
                    var current = ReadValue(regKey, valueName);
                    if (current.State == RegistryReadState.Missing)
                        return AlreadyAbsent();
                    if (requireMatch && !current.Matches(item.Value, item.Kind))
                        throw new IOException("The registry value has changed since it was read.");

                    facts = facts with
                    {
                        ValueType = current.Kind.ToString(),
                        PreviousValue = DescribeValue(current.Value),
                    };
                    var status = RegDeleteValue(regKey.Handle, valueName);
                    if (status == ErrorFileNotFound)
                        return AlreadyAbsent();
                    if (status != 0)
                        throw RegistryError(status);

                    var revertStep = new RegistryRevertStep
                    {
                        Action = RevertAction.RestorePrevious,
                        Path = item.Path,
                        Name = item.Name,
                        Value = current.Value,
                        Kind = current.Kind,
                    };

                    logger.LogInformation("Deleted registry {Path}:{Name}", item.Path, item.Name!);
                    call.Changes.Add(name, description, true, revertStep, detail: facts);
                    return OpResult.Success(revertStep);
                }
                catch (UnauthorizedAccessException)
                {
                    var error = ServiceStrings.CommonErrorAccessDenied;
                    var errorDetail = ServiceStrings.Format(
                        ServiceStrings.RegistryErrorDetailAccessDeniedDelete,
                        item.Path,
                        item.Name
                    );
                    logger.LogError("Access denied deleting {Path}:{Name}", item.Path, item.Name!);
                    call.Changes.Add(
                        name,
                        description,
                        false,
                        null,
                        error,
                        errorDetail,
                        requireMatch ? null : rc => Task.FromResult(DeleteValue(rc, item)),
                        detail: facts
                    );
                    return OpResult.Fail(error, errorDetail);
                }
                catch (Exception ex)
                {
                    var error = ex.Message;
                    var errorDetail = ex.ToString();
                    logger.LogError(
                        ex,
                        "Failed to delete registry {Path}:{Name}",
                        item.Path,
                        item.Name!
                    );
                    call.Changes.Add(
                        name,
                        description,
                        false,
                        null,
                        error,
                        errorDetail,
                        requireMatch ? null : rc => Task.FromResult(DeleteValue(rc, item)),
                        detail: facts
                    );
                    return OpResult.Fail(error, errorDetail);
                }
            },
            logger,
            out var openError,
            out var openErrorDetail
        );

        if (result is null)
        {
            if (openError is null || ReadValue(item, logger).State == RegistryReadState.Missing)
                return AlreadyAbsent();

            call.Changes.Add(
                name,
                description,
                false,
                null,
                openError,
                openErrorDetail,
                requireMatch ? null : rc => Task.FromResult(DeleteValue(rc, item)),
                detail: facts
            );
            return OpResult.Fail(openError, openErrorDetail);
        }

        return result;
    }

    /// <summary>Creates a registry subkey, tracking created intermediate keys for revert.</summary>
    /// <param name="call">The call context carrying the change collector and logger.</param>
    /// <param name="item">The registry path of the key to create.</param>
    /// <returns>The operation result, carrying the revert step on success.</returns>
    public static OpResult CreateSubKey(OpCall call, RegistryItem item)
    {
        ArgumentNullException.ThrowIfNull(call);
        var name = ServiceStrings.RegistryName;
        var description = ServiceStrings.Format(
            ServiceStrings.RegistryDescriptionCreateKey,
            item.Path
        );
        var logger = call.Logger;

        if (!TryParsePath(item.Path, logger, out var rootKey, out var subPath))
            return OpResult.Fail($"Failed to parse registry path: {item.Path}.");

        var createdSubKeys = new List<string>();
        var facts = new RegistryKeyCreateDetail { Target = item.Path };

        try
        {
            using var regKey = OpenExisting(rootKey, subPath);
            using var newKey = regKey is null
                ? CreateSubKeyTrack(rootKey, subPath, createdSubKeys, logger)
                : null;
            if (createdSubKeys.Count == 0)
            {
                logger.LogInformation("Skip create registry {Path} (already exists)", item.Path);
                call.Changes.AddNotApplicable(
                    name,
                    description,
                    facts with
                    {
                        Reason = RegistryReasonKeyExists,
                    }
                );
                return OpResult.Success();
            }

            var revertStep = CreatedKeysRevert(item.Path, createdSubKeys);

            logger.LogInformation("Created registry key {Path}", item.Path);
            call.Changes.Add(name, description, true, revertStep, detail: facts);
            return OpResult.Success(revertStep);
        }
        catch (UnauthorizedAccessException)
        {
            var error = ServiceStrings.CommonErrorAccessDenied;
            var errorDetail = ServiceStrings.Format(
                ServiceStrings.RegistryErrorDetailAccessDeniedCreateKey,
                item.Path
            );
            logger.LogError("Access denied creating {Path}", item.Path);
            call.Changes.Add(
                name,
                description,
                false,
                CreatedKeysRevert(item.Path, createdSubKeys),
                error,
                errorDetail,
                (OpCall rc) => Task.FromResult(CreateSubKey(rc, item)),
                detail: facts
            );
            return OpResult.Fail(error, errorDetail);
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            logger.LogError(ex, "Failed to create registry {Path}", item.Path);
            call.Changes.Add(
                name,
                description,
                false,
                CreatedKeysRevert(item.Path, createdSubKeys),
                error,
                errorDetail,
                (OpCall rc) => Task.FromResult(CreateSubKey(rc, item)),
                detail: facts
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    private static RegistryRevertStep? CreatedKeysRevert(
        string path,
        List<string> createdSubKeys
    ) =>
        createdSubKeys.Count == 0
            ? null
            : new()
            {
                Action = RevertAction.CleanupCreatedKeys,
                Path = path,
                CreatedSubKeys = createdSubKeys,
            };

    /// <summary>
    ///     Deletes an entire registry key tree, backing up all values and subkeys for revert.
    /// </summary>
    /// <param name="call">The call context carrying the change collector and logger.</param>
    /// <param name="item">The registry path of the key tree to delete.</param>
    /// <returns>The operation result, carrying the revert step on success.</returns>
    public static OpResult DeleteSubKeyTree(OpCall call, RegistryItem item)
    {
        ArgumentNullException.ThrowIfNull(call);
        var name = ServiceStrings.RegistryName;
        var description = ServiceStrings.Format(
            ServiceStrings.RegistryDescriptionDeleteKey,
            item.Path
        );
        var logger = call.Logger;

        if (!TryParsePath(item.Path, logger, out var rootKey, out var subPath))
            return OpResult.Fail($"Failed to parse registry path: {item.Path}.");

        var facts = new RegistryKeyRemoveDetail { Target = item.Path };

        try
        {
            using var regKey = OpenExisting(rootKey, subPath);
            if (regKey == null)
            {
                logger.LogInformation("Skip delete registry key {Path} (not found)", item.Path);
                call.Changes.AddNotApplicable(
                    name,
                    description,
                    facts with
                    {
                        Reason = RegistryReasonKeyAbsent,
                    }
                );
                return OpResult.Success();
            }

            var (subSteps, backupComplete) = BackupRegistryTree(regKey, item.Path, logger);
            if (!backupComplete)
            {
                var error = ServiceStrings.Format(
                    ServiceStrings.RegistryErrorBackupTruncated,
                    item.Path
                );
                logger.LogError("Registry subtree backup truncated for {Path}", item.Path);
                call.Changes.Add(
                    name,
                    description,
                    false,
                    null,
                    error,
                    error,
                    (OpCall rc) => Task.FromResult(DeleteSubKeyTree(rc, item)),
                    detail: facts
                );
                return OpResult.Fail(error, error);
            }

            rootKey.DeleteSubKeyTree(subPath, false);

            var revertStep = new RegistryRevertStep
            {
                Action = RevertAction.RestoreKeyTree,
                Path = item.Path,
                SubSteps = subSteps,
            };

            logger.LogInformation("Deleted registry key tree {Path}", item.Path);
            call.Changes.Add(name, description, true, revertStep, detail: facts);
            return OpResult.Success(revertStep);
        }
        catch (UnauthorizedAccessException)
        {
            var error = ServiceStrings.RegistryErrorAccessDeniedProtectedHive;
            var errorDetail = ServiceStrings.Format(
                ServiceStrings.RegistryErrorDetailAccessDeniedDeleteKeyTree,
                item.Path
            );
            logger.LogError("Access denied deleting {Path}", item.Path);
            call.Changes.Add(
                name,
                description,
                false,
                null,
                error,
                errorDetail,
                (OpCall rc) => Task.FromResult(DeleteSubKeyTree(rc, item)),
                detail: facts
            );
            return OpResult.Fail(error, errorDetail);
        }
        catch (Exception ex)
        {
            var error = ex.Message;
            var errorDetail = ex.ToString();
            logger.LogError(ex, "Failed to delete subkey tree {Path}", item.Path);
            call.Changes.Add(
                name,
                description,
                false,
                null,
                error,
                errorDetail,
                (OpCall rc) => Task.FromResult(DeleteSubKeyTree(rc, item)),
                detail: facts
            );
            return OpResult.Fail(error, errorDetail);
        }
    }

    private static (List<RegistryRevertStep> Steps, bool IsComplete) BackupRegistryTree(
        RegistryKey key,
        string keyPath,
        ILogger? logger
    )
    {
        var steps = new List<RegistryRevertStep>();
        var truncated = false;
        BackupRegistryTreeRecursive(key, keyPath, steps, 0, ref truncated, logger);
        return (steps, !truncated);
    }

    // walks the full subkey tree to snapshot every value before deletion
    // depth and count limits prevent runaway recursion on massive hives
    private static void BackupRegistryTreeRecursive(
        RegistryKey key,
        string keyPath,
        List<RegistryRevertStep> steps,
        int depth,
        ref bool truncated,
        ILogger? logger
    )
    {
        if (depth > 15 || steps.Count > 5000)
        {
            truncated = true;
            logger?.LogWarning(
                "Registry subtree backup limit reached at {Path} (depth: {Depth}, items: {Count})",
                keyPath,
                depth,
                steps.Count
            );
            return;
        }

        steps.Add(new RegistryRevertStep { Action = RevertAction.RestoreKey, Path = keyPath });

        foreach (var valueName in key.GetValueNames())
        {
            if (steps.Count > 5000)
            {
                truncated = true;
                return;
            }

            var current = ReadValue(key, valueName);
            if (current.State != RegistryReadState.Present)
                throw new IOException(
                    $"Registry value changed during backup: {keyPath}:{valueName}."
                );

            steps.Add(
                new RegistryRevertStep
                {
                    Action = RevertAction.RestorePrevious,
                    Path = keyPath,
                    Name = string.IsNullOrEmpty(valueName) ? null : valueName,
                    Value = current.Value,
                    Kind = current.Kind,
                }
            );
        }

        foreach (var subKeyName in key.GetSubKeyNames())
        {
            if (steps.Count > 5000)
            {
                truncated = true;
                return;
            }

            using var subKey = key.OpenSubKey(subKeyName, false)
                ?? throw new IOException($@"Cannot back up {keyPath}\{subKeyName}.");
            BackupRegistryTreeRecursive(
                subKey,
                $@"{keyPath}\{subKeyName}",
                steps,
                depth + 1,
                ref truncated,
                logger
            );
        }
    }

    /// <summary>Writes multiple distinct registry values, recording one change per item.</summary>
    /// <param name="call">The shared call context for all items.</param>
    /// <param name="items">
    ///     The registry items to write. All are attempted; the first failure is returned.
    /// </param>
    public static OpResult Write(OpCall call, params RegistryItem[] items)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(items);

        // Materialise before aggregating: a lazy sequence would stop at the first failure.
        return OpResult.FirstFailure(items.Distinct().Select(item => Write(call, item)).ToList());
    }

    /// <summary>Deletes multiple distinct registry values, recording one change per item.</summary>
    /// <param name="call">The shared call context for all items.</param>
    /// <param name="items">
    ///     The registry items to delete. All are attempted; the first failure is returned.
    /// </param>
    public static OpResult DeleteValue(OpCall call, params RegistryItem[] items)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(items);

        return OpResult.FirstFailure(
            items.Distinct().Select(item => DeleteValue(call, item)).ToList()
        );
    }

    private static T? ConvertRegistryValue<T>(object value)
    {
        if (value is T t)
            return t;

        var tType = typeof(T);
        var targetType = Nullable.GetUnderlyingType(tType) ?? tType;

        if (targetType == typeof(byte[]) && value is byte[] bytes)
            return (T)(object)bytes;

        if (targetType == typeof(string[]) && value is string[] arr)
            return (T)(object)arr;

        // Bool: Registry sometimes saves DWORD 0/1 or string "true/false", "1"/"0", "yes"/"no"
        if (targetType == typeof(bool))
            return value switch
            {
                int i => (T)(object)(i != 0),
                long l => (T)(object)(l != 0),
                string s when bool.TryParse(s, out var b) => (T)(object)b,
                string s
                    when s.Equals("1") || s.Equals("yes", StringComparison.OrdinalIgnoreCase) => (T)
                    (object)true,
                string s when s.Equals("0") || s.Equals("no", StringComparison.OrdinalIgnoreCase) =>
                    (T)(object)false,
                _ => default,
            };

        if (targetType.IsEnum)
        {
            if (value is string es)
                return (T)Enum.Parse(targetType, es, true);

            var enumUnderlying = Enum.GetUnderlyingType(targetType);
            var num = Convert.ChangeType(value, enumUnderlying, CultureInfo.InvariantCulture);
            return (T)Enum.ToObject(targetType, num!);
        }

        var converted = Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        return (T)converted!;
    }

    private static RegistryKey CreateSubKeyTrack(
        RegistryKey root,
        string subPath,
        List<string> createdSubKeys,
        ILogger? logger
    )
    {
        const int createdNewKey = 1;
        var current = new SafeRegistryHandle((nint)GetHive(root), ownsHandle: false);
        int length = 0;
        try
        {
            // Only the create disposition proves ownership if another writer raced the probe.
            foreach (string part in subPath.Split('\\'))
            {
                int status = RegCreateKeyEx(
                    current,
                    part,
                    0,
                    0,
                    0,
                    RegistryRights.ReadKey | RegistryRights.WriteKey,
                    0,
                    out var next,
                    out var disposition
                );
                if (status != 0)
                {
                    next.Dispose();
                    throw RegistryError(status);
                }

                current.Dispose();
                current = next;
                length += part.Length + (length == 0 ? 0 : 1);
                if (disposition == createdNewKey)
                {
                    var created = $@"{root.Name}\{subPath[..length]}";
                    createdSubKeys.Add(created);
                    logger?.LogDebug("Created registry subkey: {Path}", created);
                }
            }
            return RegistryKey.FromHandle(current);
        }
        catch
        {
            current.Dispose();
            throw;
        }
    }

    /// <summary>Removes empty registry keys that were created during an apply operation.</summary>
    /// <remarks>
    ///     Only deletes keys that were created during apply (tracked in
    ///     <paramref name="createdSubKeys" />) and are now completely empty (no values, no
    ///     subkeys). Sorts by path depth descending so child keys are deleted before parents.
    /// </remarks>
    /// <param name="createdSubKeys">The list of registry key paths that were created.</param>
    /// <param name="logger">Optional logger; <see langword="null" /> means silent.</param>
    /// <returns>Whether cleanup completed and whether any keys were removed.</returns>
    public static (bool Succeeded, bool ModifiedSystem) CleanupEmptyKeys(
        IEnumerable<string> createdSubKeys,
        ILogger? logger = null
    )
    {
        var succeeded = true;
        var modifiedSystem = false;
        var sortedKeys = createdSubKeys
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(k => k.Count(c => c == '\\'))
            .ToList();

        foreach (var fullPath in sortedKeys)
            try
            {
                if (
                    !TryParsePath(fullPath, logger, out var root, out var subPath)
                    || subPath.Length == 0
                )
                {
                    succeeded = false;
                    continue;
                }

                using var key = OpenExisting(root, subPath);

                if (key == null)
                    continue;

                if (key is { SubKeyCount: 0, ValueCount: 0 })
                {
                    var idx = subPath.LastIndexOf('\\');
                    var parentPath = idx > 0 ? subPath[..idx] : string.Empty;
                    var keyName = idx > 0 ? subPath[(idx + 1)..] : subPath;

                    if (string.IsNullOrEmpty(parentPath))
                    {
                        root.DeleteSubKey(keyName);
                    }
                    else
                    {
                        using var parent = OpenExisting(
                            root,
                            parentPath,
                            RegistryRights.ReadKey | RegistryRights.WriteKey
                        );
                        if (parent == null)
                            continue;
                        parent.DeleteSubKey(keyName);
                    }

                    modifiedSystem = true;
                    using var remaining = OpenExisting(root, subPath);
                    if (remaining is { SubKeyCount: 0, ValueCount: 0 })
                    {
                        succeeded = false;
                        logger?.LogError(
                            "Empty registry key still exists after cleanup: {Path}",
                            fullPath
                        );
                        continue;
                    }

                    logger?.LogInformation("Cleaned up empty registry key {Path}", fullPath);
                }
            }
            catch (Exception ex)
            {
                succeeded = false;
                logger?.LogError(ex, "Failed to cleanup registry key: {Path}", fullPath);
            }
        return (succeeded, modifiedSystem);
    }

    #region Helpers

    internal const string RegistryReasonValueAbsent = "registry.valueAbsent";
    internal const string RegistryReasonKeyExists = "registry.keyExists";
    internal const string RegistryReasonKeyAbsent = "registry.keyAbsent";

    /// <summary>
    ///     A value as it is shown to the user, never localized. Nothing to show stays null.
    /// </summary>
    private static string? DescribeValue(object? value) =>
        value switch
        {
            null => null,
            Array array => string.Join(", ", array.Cast<object?>()),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };

    #endregion Helpers
}

internal enum RegistryReadState
{
    Missing,
    Present,
    Error,
}

internal readonly record struct RegistryValueRead(
    RegistryReadState State,
    RegistryValueKind Kind = RegistryValueKind.Unknown,
    object? Value = null
)
{
    internal uint? StringFlags(uint? missing = null) =>
        State switch
        {
            RegistryReadState.Missing => missing,
            RegistryReadState.Present
                when Kind == RegistryValueKind.String
                    && Value is string text
                    && uint.TryParse(
                        text,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var flags
                    ) => flags,
            _ => null,
        };

    internal bool Matches(object? expected, RegistryValueKind kind) =>
        State == RegistryReadState.Present
        && Kind == kind
        && RegistryValues.Equal(Value, expected, kind);
}
