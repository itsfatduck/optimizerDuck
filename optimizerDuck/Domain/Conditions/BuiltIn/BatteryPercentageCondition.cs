using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Domain.Conditions;

public sealed class BatteryPercentageCondition : ConditionBase
{
    public override ConditionResult Evaluate(SystemInfo snapshot) =>
        Evaluate(snapshot, HibernationService.HasSystemBattery);

    internal static ConditionResult Evaluate(SystemInfo snapshot, Func<bool?> hasBattery)
    {
        var windows = new Windows11_24H2OrGreaterCondition().Evaluate(snapshot);
        if (windows.IsBlocking)
            return windows;

        return hasBattery() switch
        {
            false => ConditionResult.Unsupported(
                () => Loc.Instance["Condition.Battery.Title"],
                () => Loc.Instance["Condition.Battery.Description"]
            ),
            true => windows,
            null => ConditionResult.Error(),
        };
    }
}
