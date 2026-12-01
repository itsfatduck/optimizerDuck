using System.IO;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;

namespace optimizerDuck.Domain.Conditions;

/// <summary>
///     Requires Windows Recall (AI Explorer) to be present on the machine. Recall ships with the
///     Windows AI shell components, installed only on Windows 11 24H2+ systems that have the
///     feature, so a build check alone would mark a plain 24H2 machine as supported.
/// </summary>
public sealed class RecallInstalledCondition : ConditionBase
{
    internal static bool HasRecallComponents(
        Func<string, bool> directoryExists,
        string windowsDirectory
    ) =>
        directoryExists(Path.Combine(windowsDirectory, "System32", "CoreAISpeech"))
        || directoryExists(
            Path.Combine(
                windowsDirectory,
                "SystemApps",
                "MicrosoftWindows.Client.CoreAI_cw5n1h2txyewy"
            )
        );

    public override ConditionResult Evaluate(SystemInfo snapshot)
    {
        var isSupported =
            TryGetOsBuild(snapshot, out var build)
            && build >= WindowsBuilds.Windows11_24H2
            && HasRecallComponents(
                Directory.Exists,
                Environment.GetFolderPath(Environment.SpecialFolder.Windows)
            );

        return isSupported
            ? ConditionResult.Available
            : ConditionResult.Unsupported(
                () => Loc.Instance["Condition.Recall.Title"],
                () => Loc.Instance["Condition.Recall.Description"]
            );
    }
}
