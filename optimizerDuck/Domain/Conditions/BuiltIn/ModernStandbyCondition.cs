using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Conditions;

public sealed class ModernStandbyCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot) =>
        Evaluate(snapshot, HibernationService.SupportsModernStandby);

    internal static ConditionResult Evaluate(SystemInfo snapshot, Func<bool?> supportsModernStandby)
    {
        var laptop = new LaptopWindows10_2004OrGreaterCondition().Evaluate(snapshot);
        if (laptop.IsBlocking)
            return laptop;

        return supportsModernStandby() switch
        {
            false => ConditionResult.Unsupported(
                () => Loc.Instance["Condition.ModernStandby.Title"],
                () => Loc.Instance["Condition.ModernStandby.Description"]
            ),
            true => laptop,
            null => ConditionResult.Error(),
        };
    }
}
