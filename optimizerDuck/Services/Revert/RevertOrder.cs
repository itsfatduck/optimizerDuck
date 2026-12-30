using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Services.Revert;

internal static class RevertOrder
{
    internal static bool Overlaps(IRevertStep first, IRevertStep second) =>
        (first, second) switch
        {
            (RegistryRevertStep a, RegistryRevertStep b) => RegistryOverlaps(a, b),
            (ServiceRevertStep a, ServiceRevertStep b) => Same(a.ServiceName, b.ServiceName),
            (ScheduledTaskRevertStep a, ScheduledTaskRevertStep b) => Same(
                a.FullPath.TrimStart('\\'),
                b.FullPath.TrimStart('\\')
            ),
            (UsbPowerRevertStep a, UsbPowerRevertStep b) => a.States.Any(x =>
                b.States.Any(y => Same(x.InstanceName, y.InstanceName))
            ),
            (PowerSettingRevertStep a, PowerSettingRevertStep b) => a.SchemeId == b.SchemeId
                && a.SubgroupId == b.SubgroupId
                && a.SettingId == b.SettingId,
            (PowerPlanRevertStep plan, PowerSettingRevertStep setting) => plan.InstalledSchemeId
                == setting.SchemeId,
            (PowerSettingRevertStep setting, PowerPlanRevertStep plan) => plan.InstalledSchemeId
                == setting.SchemeId,
            // Hibernation and the active scheme are singletons. Shell and damaged steps
            // have no reliable address to distinguish two writes of the same kind.
            _ => Same(first.Type, second.Type),
        };

    private static bool Same(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool RegistryOverlaps(RegistryRevertStep first, RegistryRevertStep second)
    {
        foreach (var a in Targets(first))
        foreach (var b in Targets(second))
        {
            if (a.Path is null || b.Path is null)
                return true;
            if (Same(a.Path, b.Path))
            {
                if (a.Name is null || b.Name is null || Same(a.Name, b.Name))
                    return true;
            }
            else if (
                (a.Name is null && Contains(a.Path, b.Path))
                || (b.Name is null && Contains(b.Path, a.Path))
            )
                return true;
        }
        return false;
    }

    private static bool Contains(string parent, string child) =>
        child.Length > parent.Length
        && child[parent.Length] == '\\'
        && child.StartsWith(parent, StringComparison.OrdinalIgnoreCase);

    private static string? OrderPath(string path)
    {
        var key = RegistryService.CanonicalPath(path);
        // Merged classes, user hives and numbered control sets may alias another root.
        // Keep those steps ordered without resolving machine-specific links from a backup.
        if (
            key is null
            || key.StartsWith("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("HKEY_CURRENT_CONFIG", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(@"HKEY_USERS\S-", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(
                @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet",
                StringComparison.OrdinalIgnoreCase
            )
        )
            return null;
        return key;
    }

    private static IEnumerable<(string? Path, string? Name)> Targets(RegistryRevertStep step)
    {
        // Null covers the subtree. An empty name is the key's default value.
        var name = step.Action is RevertAction.RestorePrevious or RevertAction.NoPreviousValue
            ? step.Name ?? string.Empty
            : null;
        yield return (OrderPath(step.Path), name);

        if (step.CreatedSubKeys is { } created)
            foreach (var path in created)
                yield return (OrderPath(path), null);

        if (step.SubSteps is { } nested)
            foreach (var child in nested)
            foreach (var target in Targets(child))
                yield return target;
    }
}
