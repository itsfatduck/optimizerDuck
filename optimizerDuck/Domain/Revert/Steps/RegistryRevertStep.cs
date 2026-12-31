using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Revert.Steps;

/// <summary>
///     Represents a revert step that restores or deletes a registry value.
/// </summary>
public class RegistryRevertStep : IRevertStep
{
    /// <summary>
    ///     Gets the action to perform (e.g., restore previous value, delete value,
    ///     restore key tree).
    /// </summary>
    public RevertAction Action { get; init; }

    /// <summary>
    ///     Gets the registry key path, for example
    ///     <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer</c>.
    /// </summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    ///     Gets the registry value name, or <see langword="null" /> for the default value.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    ///     Gets the list of subkeys that were created during the apply operation.
    ///     Ordered deepest first for correct cleanup order.
    /// </summary>
    public IReadOnlyList<string>? CreatedSubKeys { get; init; }

    /// <summary>
    ///     Gets nested sub-steps to perform a complex action like restoring a full registry tree.
    /// </summary>
    public IReadOnlyList<RegistryRevertStep>? SubSteps { get; init; }

    /// <summary>
    ///     Gets the original registry value to restore, or <see langword="null" /> if
    ///     the value did not exist.
    /// </summary>
    public object? Value { get; init; }

    /// <summary>
    ///     Gets the registry value kind (DWord, QWord, String, Binary, MultiString, ExpandString).
    /// </summary>
    public RegistryValueKind Kind { get; init; }

    internal uint? FlagMask { get; init; }

    /// <inheritdoc />
    public string Type => "Registry";

    /// <inheritdoc />
    public string Description =>
        Action switch
        {
            RevertAction.RestorePrevious => Loc.Instance[
                "Revert.Registry.Description.Restore",
                Path,
                string.IsNullOrEmpty(Name) ? "(Default)" : Name
            ],
            RevertAction.NoPreviousValue => Loc.Instance[
                "Revert.Registry.Description.Delete",
                Path,
                string.IsNullOrEmpty(Name) ? "(Default)" : Name
            ],
            RevertAction.RestoreKey => Loc.Instance["Revert.Registry.Description.RestoreKey", Path],
            RevertAction.DeleteKey or RevertAction.CleanupCreatedKeys => Loc.Instance[
                "Revert.Registry.Description.DeleteKey",
                Path
            ],
            RevertAction.RestoreKeyTree => Loc.Instance[
                "Revert.Registry.Description.RestoreKey",
                Path
            ],
            _ => Loc.Instance["Revert.Registry.Description.RevertUnknown", Path],
        };

    /// <inheritdoc />
    public async Task<bool> ExecuteAsync(RevertContext context, ILogger logger)
    {
        var opCall = new OpCall { Logger = logger, Changes = context.Changes };
        // v1 used null + created keys for both key-only work and a real default-value write.
        var ambiguousLegacyAction =
            Action == RevertAction.NoPreviousValue && Name is null && CreatedSubKeys?.Count > 0;
        if (ambiguousLegacyAction)
        {
            var current = RegistryService.ReadValue(new RegistryItem(Path), logger);
            if (current.State != RegistryReadState.Missing)
                throw VerificationError(
                    $"Legacy backup cannot tell whether it wrote the default value at {Path}. "
                        + "Review that value manually before clearing the backup. Nothing was changed by this step."
                );
        }

        var expected = Value;
        OpResult result = Action switch
        {
            RevertAction.NoPreviousValue when !ambiguousLegacyAction => RegistryService.DeleteValue(
                opCall,
                new RegistryItem(Path, Name)
            ),

            RevertAction.NoPreviousValue => OpResult.Success(),
            RevertAction.CleanupCreatedKeys when CreatedSubKeys?.Count > 0 => OpResult.Success(),

            RevertAction.RestorePrevious when FlagMask is uint mask => RestoreFlag(
                opCall,
                mask,
                out expected
            ),
            RevertAction.RestorePrevious => Value == null
                ? RegistryService.DeleteValue(opCall, new RegistryItem(Path, Name))
                : RegistryService.Write(opCall, new RegistryItem(Path, Name, Value, Kind)),
            RevertAction.RestoreKey => RegistryService.CreateSubKey(opCall, new RegistryItem(Path)),

            RevertAction.DeleteKey => RegistryService.DeleteSubKeyTree(
                opCall,
                new RegistryItem(Path)
            ),

            RevertAction.RestoreKeyTree => await ExecuteSubStepsAsync(context, logger)
                .ConfigureAwait(false)
                ? OpResult.Success()
                : OpResult.Fail(Description),

            _ => OpResult.Fail(Description),
        };

        if (!result.Ok)
            throw new StepExecutionException(result.Error ?? Description, result.ErrorDetail);

        if (!ambiguousLegacyAction)
            VerifyRestore(opCall, expected);

        if (CreatedSubKeys?.Count > 0)
        {
            var (cleaned, modified) = RegistryService.CleanupEmptyKeys(CreatedSubKeys, logger);
            if (modified)
                context.Changes.AddIrreversible(Type, Description);
            if (!cleaned)
                throw VerificationError($"Could not clean up created registry keys at {Path}.");
        }

        return true;
    }

    private OpResult RestoreFlag(OpCall call, uint mask, out object? expected)
    {
        var saved = new RegistryValueRead(RegistryReadState.Present, Kind, Value);
        var current = RegistryService.ReadValue(new RegistryItem(Path, Name), call.Logger);
        if (saved.StringFlags() is not uint before || current.StringFlags() is not uint live)
            throw VerificationError($"Cannot read the flags at {Path}:{Name}.");

        var restored = (live & ~mask) | (before & mask);
        expected =
            restored == live ? current.Value
            : restored == before ? Value
            : restored.ToString(CultureInfo.InvariantCulture);
        return RegistryService.WriteIfUnchanged(
            call,
            new RegistryItem(Path, Name, expected, Kind),
            current
        );
    }

    /// <inheritdoc />
    public JsonObject ToData()
    {
        var obj = new JsonObject
        {
            [nameof(Action)] = Action.ToString(),
            [nameof(Path)] = Path,
            [nameof(Name)] = Name,
            [nameof(Kind)] = Kind.ToString(),
        };

        if (FlagMask is uint mask)
            obj[nameof(FlagMask)] = mask;

        if (CreatedSubKeys?.Count > 0)
        {
            var subKeys = new JsonArray();
            foreach (var key in CreatedSubKeys)
                subKeys.Add(key);
            obj[nameof(CreatedSubKeys)] = subKeys;
        }

        if (SubSteps?.Count > 0)
        {
            var subArray = new JsonArray();
            foreach (var step in SubSteps)
                subArray.Add(step.ToData());
            obj[nameof(SubSteps)] = subArray;
        }

        // Serialize Value based on Kind to ensure deterministic JSON and avoid
        // rendering ambiguities.
        if (Value == null)
        {
            obj[nameof(Value)] = null;
            return obj;
        }

        switch (Kind)
        {
            case RegistryValueKind.DWord:
                obj[nameof(Value)] = Convert.ToInt32(Value);
                break;
            case RegistryValueKind.QWord:
                obj[nameof(Value)] = Convert.ToInt64(Value);
                break;
            case RegistryValueKind.String:
            case RegistryValueKind.ExpandString:
                obj[nameof(Value)] = Value.ToString();
                break;
            case RegistryValueKind.MultiString:
                if (Value is string[] sa)
                {
                    var arr = new JsonArray();
                    foreach (var s in sa)
                        arr.Add(s);
                    obj[nameof(Value)] = arr;
                }
                else
                {
                    obj[nameof(Value)] = Value.ToString();
                }
                break;
            case RegistryValueKind.None:
            case RegistryValueKind.Binary:
                if (Value is byte[] bytes)
                    obj[nameof(Value)] = Convert.ToBase64String(bytes);
                else
                    obj[nameof(Value)] = Value.ToString();
                break;
            default:
                obj[nameof(Value)] = Value switch
                {
                    int i => JsonValue.Create(i),
                    long l => JsonValue.Create(l),
                    bool b => JsonValue.Create(b),
                    string[] arr => ToJsonArray(arr),
                    _ => JsonValue.Create(Value.ToString()),
                };
                break;
        }

        return obj;
    }

    private static JsonArray ToJsonArray(string[] values)
    {
        var arr = new JsonArray();
        foreach (var item in values)
            arr.Add(item);
        return arr;
    }

    /// <summary>
    ///     Deserializes a <see cref="RegistryRevertStep" /> from JSON data.
    /// </summary>
    /// <param name="data">The JSON data to deserialize.</param>
    /// <returns>A new <see cref="RegistryRevertStep" /> instance.</returns>
    public static RegistryRevertStep FromData(JsonObject data) => ReadStep(data, null);

    private static RegistryRevertStep ReadStep(JsonObject data, string? treeRoot)
    {
        var action = ReadEnum<RevertAction>(data, nameof(Action));
        var path = data[nameof(Path)]?.GetValue<string>();
        if (path is null || RegistryService.CanonicalPath(path) is not { } target)
            throw new FormatException("The registry backup has an invalid path.");
        if (
            treeRoot is not null
            && (
                action is not (RevertAction.RestoreKey or RevertAction.RestorePrevious)
                || !AtOrBelow(treeRoot, target)
            )
        )
            throw new FormatException("The registry tree contains an invalid restore target.");
        if (
            action is RevertAction.RestorePrevious or RevertAction.NoPreviousValue
            && !data.ContainsKey(nameof(Name))
        )
            throw new FormatException("The registry backup is missing its Name field.");
        if (
            action == RevertAction.CleanupCreatedKeys
            && data[nameof(CreatedSubKeys)] is not JsonArray { Count: > 0 }
        )
            throw new FormatException("The registry backup is missing the created key paths.");
        if (
            action == RevertAction.RestoreKeyTree
            && (!target.Contains('\\') || data[nameof(SubSteps)] is not JsonArray { Count: > 0 })
        )
            throw new FormatException(
                "The registry tree backup requires a subkey and restore steps."
            );
        var kind = ReadEnum<RegistryValueKind>(data, nameof(Kind));
        var token = data[nameof(Value)];

        if (action == RevertAction.RestorePrevious && !data.ContainsKey(nameof(Value)))
            throw new FormatException("The registry backup is missing its Value field.");
        if (treeRoot is not null && action == RevertAction.RestorePrevious && token is null)
            throw new FormatException("A registry tree cannot contain a value deletion.");
        if (action == RevertAction.NoPreviousValue && token is not null)
            throw new FormatException("A missing registry value cannot have previous data.");

        object? value = token is null
            ? null
            : kind switch
            {
                RegistryValueKind.DWord => int.Parse(
                    JsonNodeHelpers.AsString(token)!,
                    CultureInfo.InvariantCulture
                ),
                RegistryValueKind.QWord => long.Parse(
                    JsonNodeHelpers.AsString(token)!,
                    CultureInfo.InvariantCulture
                ),
                RegistryValueKind.String or RegistryValueKind.ExpandString =>
                    token.GetValue<string>(),
                RegistryValueKind.MultiString when token is JsonArray arr => arr.Select(item =>
                        item?.GetValue<string>()
                        ?? throw new FormatException("A registry multi-string cannot contain null.")
                    )
                    .ToArray(),
                RegistryValueKind.Binary or RegistryValueKind.None => Convert.FromBase64String(
                    token.GetValue<string>()
                ),
                _ => throw new FormatException($"Invalid registry backup value for {kind}."),
            };

        uint? flagMask = null;
        if (data.TryGetPropertyValue(nameof(FlagMask), out var rawMask))
        {
            if (
                treeRoot is not null
                || action != RevertAction.RestorePrevious
                || kind != RegistryValueKind.String
                || value is null
                || !JsonNodeHelpers.TryGetUInt32(rawMask, out var mask)
                || !uint.IsPow2(mask)
            )
                throw new FormatException("Invalid registry flag backup.");
            flagMask = mask;
        }

        List<string>? createdSubKeys = null;
        if (data[nameof(CreatedSubKeys)]?.AsArray() is { Count: > 0 } subKeysArray)
        {
            if (
                treeRoot is not null
                || action
                    is not (
                        RevertAction.CleanupCreatedKeys
                        or RevertAction.NoPreviousValue
                        or RevertAction.RestorePrevious
                    )
            )
                throw new FormatException("This registry restore step cannot clean up keys.");

            createdSubKeys = new List<string>(subKeysArray.Count);
            foreach (var item in subKeysArray)
            {
                var key = item?.GetValue<string>();
                if (
                    key is null
                    || RegistryService.CanonicalPath(key) is not { } created
                    || !created.Contains('\\')
                    || (
                        !AtOrBelow(created, target)
                        && !(action == RevertAction.RestorePrevious && AtOrBelow(target, created))
                    )
                )
                    throw new FormatException(
                        "The registry backup contains an unrelated cleanup key."
                    );
                createdSubKeys.Add(key);
            }
        }

        List<RegistryRevertStep>? subSteps = null;
        if (data[nameof(SubSteps)] is JsonArray { Count: > 0 } stepsArray)
        {
            if (action != RevertAction.RestoreKeyTree)
                throw new FormatException("Only a registry tree can contain restore steps.");
            subSteps = new List<RegistryRevertStep>(stepsArray.Count);
            foreach (var stepToken in stepsArray)
            {
                if (stepToken is not JsonObject stepObj)
                    throw new FormatException("The registry tree backup contains an invalid step.");
                subSteps.Add(ReadStep(stepObj, target));
            }
        }

        return new RegistryRevertStep
        {
            Action = action,
            Path = path,
            Name = data[nameof(Name)]?.GetValue<string>(),
            Value = value,
            Kind = kind,
            FlagMask = flagMask,
            CreatedSubKeys = createdSubKeys,
            SubSteps = subSteps,
        };
    }

    private static bool AtOrBelow(string parent, string path) =>
        path.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
        && (path.Length == parent.Length || path[parent.Length] == '\\');

    private static T ReadEnum<T>(JsonObject data, string field)
        where T : struct, Enum
    {
        var text = JsonNodeHelpers.AsString(data[field]);
        if (
            text is null
            || text.Contains(',')
            || !Enum.TryParse<T>(text, out var value)
            || !Enum.IsDefined(value)
        )
            throw new FormatException($"Invalid registry backup field: {field}.");
        return value;
    }

    private void VerifyRestore(OpCall call, object? expected)
    {
        switch (Action)
        {
            case RevertAction.NoPreviousValue:
            case RevertAction.RestorePrevious:
            {
                var actual = RegistryService.ReadValue(new RegistryItem(Path, Name), call.Logger);
                if (actual.State == RegistryReadState.Error)
                    throw VerificationError($"Could not read the registry value at {Path}:{Name}.");

                if (
                    expected is null
                        ? actual.State != RegistryReadState.Missing
                        : !actual.Matches(expected, Kind)
                )
                    throw VerificationError(
                        $"Registry verify failed at {Path}:{Name}: expected {Kind} '{expected}', "
                            + $"read {actual.State} ({actual.Kind} '{actual.Value}')."
                    );
                break;
            }
            case RevertAction.RestoreKey:
                if (
                    !RegistryService.TryKeyExists(
                        new RegistryItem(Path),
                        out var restoreExists,
                        call.Logger
                    )
                )
                    throw new StepExecutionException(
                        $"Registry verify failed at {Path}: could not query the key.",
                        null
                    );
                if (!restoreExists)
                    throw new StepExecutionException(
                        $"Registry verify failed at {Path}: expected key to exist, but it was missing",
                        null
                    );
                break;
            case RevertAction.DeleteKey:
                if (
                    !RegistryService.TryKeyExists(
                        new RegistryItem(Path),
                        out var deleteExists,
                        call.Logger
                    )
                )
                    throw new StepExecutionException(
                        $"Registry verify failed at {Path}: could not query the key.",
                        null
                    );
                if (deleteExists)
                    throw new StepExecutionException(
                        $"Registry verify failed at {Path}: expected key to be absent, but it still exists",
                        null
                    );
                break;
            default:
                break;
        }
    }

    private static StepExecutionException VerificationError(string detail) =>
        new(Loc.Instance["Revert.Error.StepFailed"], detail);

    private async Task<bool> ExecuteSubStepsAsync(RevertContext context, ILogger logger)
    {
        if (SubSteps is not { Count: > 0 })
            return false;
        foreach (var step in SubSteps)
        {
            if (!await step.ExecuteAsync(context, logger))
                return false;
        }
        return true;
    }
}

/// <summary>
///     Specifies the type of revert action to perform on a registry value.
/// </summary>
public enum RevertAction
{
    /// <summary>The value did not exist before; delete it during revert.</summary>
    NoPreviousValue,

    /// <summary>Restore the previously captured value.</summary>
    RestorePrevious,

    /// <summary>The key did not exist before; delete tree during revert.</summary>
    DeleteKey,

    /// <summary>The key existed before; recreate it during revert (limited to root).</summary>
    RestoreKey,

    /// <summary>
    ///     The key tree existed before; recreate the entire tree including values
    ///     sequentially.
    /// </summary>
    RestoreKeyTree,

    /// <summary>Remove only the tracked keys that are still empty, without deleting any values.</summary>
    CleanupCreatedKeys,
}
