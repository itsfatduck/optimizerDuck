using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;

namespace optimizerDuck.Domain.Conditions;

/// <summary>
///     Requires Windows 11 22H2 (build 22621) or later.
/// </summary>
public sealed class Windows11_22H2OrGreaterCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot) =>
        TryGetOsBuild(snapshot, out var build) && build >= WindowsBuilds.Windows11_22H2
            ? ConditionResult.Available
            : ConditionResult.Unsupported(
                () => Loc.Instance["Condition.Windows11_22H2.Title"],
                () => Loc.Instance["Condition.Windows11_22H2.Description"]
            );
}
