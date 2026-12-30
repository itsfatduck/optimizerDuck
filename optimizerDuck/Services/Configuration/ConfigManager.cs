using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Configuration;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Services.Optimization;

namespace optimizerDuck.Services.Configuration;

/// <summary>
///     Manages application configuration settings stored in appsettings.json.
/// </summary>
public class ConfigManager(IConfiguration configuration, ILogger<ConfigManager> logger)
{
    private readonly string _configPath = Path.Combine(Shared.RootDirectory, FileName);
    private const string FileName = "appsettings.json";
    private static readonly JsonNodeOptions KeyOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
    private static readonly PropertyInfo[] Sections = typeof(AppSettings).GetProperties();
    private readonly OperationLifetime _lifetime = OperationLifetime.Shared;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private JsonObject? _cache;

    internal ConfigManager(
        IConfiguration configuration,
        ILogger<ConfigManager> logger,
        string directory,
        OperationLifetime? lifetime = null
    )
        : this(configuration, logger)
    {
        _configPath = Path.Combine(directory, FileName);
        if (lifetime is not null)
            _lifetime = lifetime;
    }

    internal void InitializeFromCache(JsonObject cache) => _cache = cache;

    /// <summary>Loads the settings before the options provider opens the file.</summary>
    internal static async Task<JsonObject> PrepareConfigAsync(string directory, ILogger logger)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        using var lease = await OpenLeaseAsync(path).ConfigureAwait(false);
        string? content = null;
        try
        {
            content = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        }
        catch (FileNotFoundException) { }

        var changed = content is null;
        var backupKind = "legacy";
        JsonObject candidate;
        try
        {
            candidate = content is null
                ? new JsonObject(KeyOptions)
                : ParseConfig(content, ref changed);
            changed |= RepairSettings(candidate, fillMissing: true);
            try
            {
                using var snapshot = ReadSnapshot(candidate);
            }
            catch (FormatException)
            {
                // A flat extension key and its nested form can map to the same provider key.
                MergeAliases(candidate, ref changed);
                using var repaired = ReadSnapshot(candidate);
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            logger.LogWarning(ex, "Unreadable config will be preserved before restoring defaults");
            candidate = new JsonObject(KeyOptions);
            RepairSettings(candidate, fillMissing: true);
            backupKind = "corrupt";
            changed = true;
        }

        if (changed)
        {
            var backup = content is null ? null : $"{path}.{backupKind}-{Guid.NewGuid():N}.bak";
            await WriteConfigAsync(path, candidate, backup).ConfigureAwait(false);
            if (backup is not null)
                logger.LogInformation("Saved previous config as {Backup}", backup);
        }

        return candidate;
    }

    private static ConfigurationRoot ReadSnapshot(JsonObject candidate)
    {
        using var stream = new MemoryStream(
            JsonSerializer.SerializeToUtf8Bytes(candidate, AppJsonContext.Default.JsonObject)
        );
        return (ConfigurationRoot)new ConfigurationBuilder().AddJsonStream(stream).Build();
    }

    private static void MergeAliases(JsonNode? node, ref bool changed)
    {
        if (node is JsonArray list)
        {
            foreach (var child in list)
                MergeAliases(child, ref changed);
        }
        if (node is not JsonObject section)
            return;
        foreach (var (name, value) in section.ToArray())
        {
            var separator = name.LastIndexOf(':');
            while (separator > 0 && section[name[..separator]] is not (JsonObject or JsonArray))
                separator = name.LastIndexOf(':', separator - 1);
            if (separator <= 0)
                continue;

            var key = name[(separator + 1)..];
            var parent = section[name[..separator]];
            while (parent is JsonArray array)
            {
                var next = key.IndexOf(':');
                var number = next < 0 ? key : key[..next];
                if (
                    !int.TryParse(
                        number,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var index
                    )
                    || index >= array.Count
                    || number != index.ToString(CultureInfo.InvariantCulture)
                )
                    break;
                if (next < 0)
                {
                    changed |= section.Remove(name);
                    break;
                }
                parent = array[index];
                key = key[(next + 1)..];
            }
            if (parent is JsonObject nested)
            {
                section.Remove(name);
                MergeValue(nested, key, value, ref changed);
                changed = true;
            }
        }
        foreach (var (_, child) in section)
            MergeAliases(child, ref changed);
    }

    private static JsonObject ParseConfig(string content, ref bool changed)
    {
        using var document = JsonDocument.Parse(content, ReadOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("Config root must be a JSON object.");

        return CopyObject(document.RootElement, ref changed, root: true);
    }

    private static bool RepairSettings(JsonObject candidate, bool fillMissing)
    {
        var changed = false;
        var defaults = new AppSettings();
        foreach (var section in Sections)
        {
            if (!fillMissing && !candidate.ContainsKey(section.Name))
                continue;

            var target = GetSection(candidate, section.Name, ref changed);
            var values = section.GetValue(defaults);
            foreach (var setting in section.PropertyType.GetProperties())
            {
                if (!target.TryGetPropertyValue(setting.Name, out var node) && !fillMissing)
                    continue;

                if (node is JsonValue scalar && IsValidSetting(setting, scalar))
                    continue;

                // The old ApplicationTheme.Unknown was displayed as Light.
                target[setting.Name] =
                    setting.PropertyType == typeof(ThemePreference)
                    && node is JsonValue theme
                    && string.Equals(
                        JsonNodeHelpers.AsString(theme)?.Trim(),
                        "Unknown",
                        StringComparison.OrdinalIgnoreCase
                    )
                        ? nameof(ThemePreference.Light)
                        : setting.GetValue(values)?.ToString();
                changed = true;
            }
        }
        return changed;
    }

    private static bool IsValidSetting(PropertyInfo setting, JsonValue scalar)
    {
        var type = setting.PropertyType;
        var value = JsonNodeHelpers.AsString(scalar);
        if (string.IsNullOrWhiteSpace(value))
            return false;
        if (type.IsEnum)
            return !value.Contains(',')
                && Enum.TryParse(type, value, ignoreCase: true, out var parsed)
                && Enum.IsDefined(type, parsed);
        if (type == typeof(bool))
            return bool.TryParse(value, out _);
        if (type == typeof(int))
            return int.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var timeout
                )
                && timeout > 0;
        if (setting.Name == nameof(AppSettings.AppOptions.Language))
        {
            if (scalar.GetValueKind() != JsonValueKind.String)
                return false;
            try
            {
                _ = CultureInfo.GetCultureInfo(value);
                return true;
            }
            catch (CultureNotFoundException)
            {
                return false;
            }
        }
        return true;
    }

    private static JsonObject CopyObject(JsonElement source, ref bool changed, bool root = false)
    {
        var target = new JsonObject(KeyOptions);
        foreach (var property in source.EnumerateObject())
        {
            if (root && LegacySection(property.Name) is not null)
                continue;
            MergeValue(target, property.Name, CopyValue(property.Value, ref changed), ref changed);
        }

        if (root)
            foreach (var property in source.EnumerateObject())
            {
                if (LegacySection(property.Name) is not { } section)
                    continue;

                var subkey = property.Name[(section.Length + 1)..];
                var nested = GetSection(target, section, ref changed);
                var value = CopyValue(property.Value, ref changed);
                while (subkey.IndexOf(':') is var separator && separator > 0)
                {
                    var key = subkey[..separator];
                    if (nested[key] is JsonObject branch)
                        nested = branch;
                    else if (nested[key] is not null)
                        break;
                    else
                        nested = (JsonObject)(nested[key] = new JsonObject(KeyOptions));
                    subkey = subkey[(separator + 1)..];
                }
                MergeValue(nested, subkey, value, ref changed);
                changed = true;
            }
        return target;
    }

    private static JsonNode? CopyValue(JsonElement value, ref bool changed)
    {
        if (value.ValueKind == JsonValueKind.Object)
            return CopyObject(value, ref changed);
        if (value.ValueKind == JsonValueKind.Array)
        {
            var list = new JsonArray(KeyOptions);
            foreach (var child in value.EnumerateArray())
                list.Add(CopyValue(child, ref changed));
            return list;
        }
        return value.ValueKind == JsonValueKind.Null ? null : JsonValue.Create(value.Clone());
    }

    private static string? LegacySection(string key)
    {
        var separator = key.IndexOf(':');
        if (separator <= 0 || separator == key.Length - 1)
            return null;
        foreach (var section in Sections)
            if (key.AsSpan(0, separator).Equals(section.Name, StringComparison.OrdinalIgnoreCase))
                return section.Name;
        return null;
    }

    private static JsonObject GetSection(JsonObject root, string name, ref bool changed)
    {
        if (root[name] is JsonObject section)
            return section;

        changed = true;
        section = new JsonObject(KeyOptions);
        root[name] = section;
        return section;
    }

    private static void MergeValue(JsonObject target, string key, JsonNode? value, ref bool changed)
    {
        if (!target.TryGetPropertyValue(key, out var previous))
        {
            target.Add(key, value);
            return;
        }

        changed = true;
        if (previous is null)
            target[key] = value;
        else if (previous is JsonObject existing && value is JsonObject additional)
            foreach (var (name, child) in additional)
                MergeValue(existing, name, child?.DeepClone(), ref changed);
    }

    /// <summary>
    ///     Sets a configuration value using a strongly typed property expression.
    /// </summary>
    /// <typeparam name="T">The type of the property being updated.</typeparam>
    /// <param name="property">
    ///     An expression that identifies the configuration property to update, such as
    ///     <c>x => x.App.Language</c>.
    /// </param>
    /// <param name="value">The value to assign to the specified configuration property.</param>
    /// <example>
    ///     <code>
    ///     await configManager.SetAsync(x => x.App.Language, "en");
    ///     </code>
    /// </example>
    public async Task SetAsync<T>(Expression<Func<AppSettings, T>> property, T value)
    {
        Expression expression = property.Body;
        if (expression is UnaryExpression unary && unary.NodeType == ExpressionType.Convert)
        {
            expression = unary.Operand;
        }

        if (expression is not MemberExpression member)
            throw new ArgumentException(
                $"The property expression '{property}' must be a simple member access expression such as 'x => x.App.Language'.",
                nameof(property)
            );
        // Build key from property path (e.g., App.Language -> "App:Language")
        var keyParts = new List<string>();
        var expr = member;
        while (expr != null)
        {
            keyParts.Insert(0, expr.Member.Name);
            if (expr.Expression is MemberExpression next)
                expr = next;
            else
                break;
        }
        var key = string.Join(":", keyParts);

        await SetAsync(key, value?.ToString() ?? "").ConfigureAwait(false);
    }

    /// <summary>
    ///     Sets a configuration value by key.
    /// </summary>
    /// <param name="key">The configuration key (e.g., "App:Language").</param>
    /// <param name="value">The value to set.</param>
    public Task SetAsync(string key, string value) => UpdateAsync(key, value);

    /// <summary>
    ///     Removes a configuration value by key.
    /// </summary>
    /// <param name="key">The configuration key to remove.</param>
    public Task RemoveAsync(string key) => UpdateAsync(key, null);

    private async Task UpdateAsync(string key, string? value)
    {
        // Shutdown drains accepted saves, including those still waiting for the writer.
        using var operation = _lifetime.Enter();
        var parts = key.Split(':');
        // Even an uncontended save must open, flush and replace the file off the dispatcher.
        await _lock.WaitAsync().ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            using var lease = await OpenLeaseAsync(_configPath).ConfigureAwait(false);
            var content = await File.ReadAllTextAsync(_configPath).ConfigureAwait(false);
            var changed = false;
            JsonObject candidate;
            try
            {
                candidate = ParseConfig(content, ref changed);
            }
            catch (JsonException ex)
            {
                throw new IOException("Cannot update unreadable settings.", ex);
            }

            // Only startup may repair settings, after preserving the original file.
            if (changed || RepairSettings(candidate, fillMissing: false))
                throw new IOException("Cannot update settings that require recovery.");

            using var current = ReadSnapshot(candidate);
            var existing = FindParent(candidate, parts, create: false);
            var needsWrite = value is null
                ? existing?.ContainsKey(parts[^1]) == true
                : JsonNodeHelpers.AsString(existing?[parts[^1]]) != value;
            if (needsWrite)
            {
                var target = FindParent(candidate, parts, create: true)!;
                if (value is null)
                    target.Remove(parts[^1]);
                else
                    target[parts[^1]] = value;
                if (RepairSettings(candidate, fillMissing: false))
                    throw new ArgumentException("Invalid setting value.", nameof(value));
                using var updated = ReadSnapshot(candidate);
                await WriteConfigAsync(_configPath, candidate).ConfigureAwait(false);
            }
            else if (
                JsonNode.DeepEquals(candidate, _cache)
                && configuration.AsEnumerable().SequenceEqual(current.AsEnumerable())
            )
                return;

            try
            {
                (configuration as IConfigurationRoot)?.Reload();
                _cache = candidate;
            }
            catch (Exception ex)
            {
                // Persistence succeeded; an options listener cannot turn it into a rollback.
                _cache = null;
                logger.LogError(ex, "Config saved but notifying options listeners failed");
            }
        }
        catch (FormatException ex)
        {
            throw new IOException("Cannot update settings with conflicting keys.", ex);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static async Task<FileStream> OpenLeaseAsync(string path)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return File.Open(
                    $"{path}.lock",
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }
            catch (IOException ex)
                when ((ex.HResult & 0xffff) is 32 or 33
                    && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5)
                )
            {
                await Task.Delay(25).ConfigureAwait(false);
            }
        }
    }

    private static JsonObject? FindParent(JsonObject root, string[] parts, bool create)
    {
        var current = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (current[parts[i]] is JsonObject child)
                current = child;
            else if (!create)
                return null;
            else if (current[parts[i]] is not null)
                throw new InvalidOperationException($"Config path '{parts[i]}' is not an object.");
            else
                current = (JsonObject)(current[parts[i]] = new JsonObject(KeyOptions));
        }
        return current;
    }

    private static async Task WriteConfigAsync(
        string path,
        JsonObject candidate,
        string? backup = null
    )
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (
                var stream = new FileStream(
                    temp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough | FileOptions.Asynchronous
                )
            )
            {
                await JsonSerializer
                    .SerializeAsync(stream, candidate, AppJsonContext.Default.JsonObject)
                    .ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temp, path, backup);
            else
                File.Move(temp, path);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
