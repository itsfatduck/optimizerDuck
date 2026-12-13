using System.Security.Cryptography;
using System.Text;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;

namespace optimizerDuck.Domain.Execution;

/// <summary>
///     The subjects of the built-in tools. An identifier is a permanent record key, so changing one
///     orphans the records already written under it.
/// </summary>
public static class ToolSubjects
{
    /// <summary>The scheduled task manager on the tools page.</summary>
    public static readonly OperationSubject ScheduledTasks = new(
        Guid.Parse("9F1C4A2E-7B3D-4E58-9A61-0D2F5C8B7E14"),
        "ScheduledTasks",
        "Scheduled task"
    );

    /// <summary>
    ///     The startup manager's scheduled-task list. Its toggles are reported as its own runs, not
    ///     as the task manager's.
    /// </summary>
    public static readonly OperationSubject StartupManagerTasks = new(
        Guid.Parse("34E4A189-58FA-418A-AEFB-9D384C4D586B"),
        "StartupManagerTasks",
        "Startup manager task"
    );

    /// <summary>The Startup Manager app toggles, separate from scheduled task toggles.</summary>
    public static readonly OperationSubject StartupManagerApps = new(
        Guid.Parse("AF0329AF-8859-48F9-A911-6FE238531403"),
        "StartupManagerApps",
        "Startup manager app"
    );

    /// <summary>The Disk Cleanup tool's single-category and batch runs.</summary>
    public static readonly OperationSubject DiskCleanup = new(
        Guid.Parse("45C8D663-6B3F-4F9D-94C1-36EAEB85FDF8"),
        "DiskCleanup",
        "Disk Cleanup"
    );

    /// <summary>The AppX removal tool's batch runs.</summary>
    public static readonly OperationSubject AppX = new(
        Guid.Parse("EE4455CD-DE84-4CC9-BD93-67379C324667"),
        "AppX",
        "AppX removal"
    );

    internal static OperationSubject Customize(ICustomizeSetting setting)
    {
        // The discovered type is the setting's identity; translated labels are not record keys.
        var key = $"Customize.{setting.GetType().FullName}";
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        return new OperationSubject(new Guid(hash[..16]), key, setting.LogName());
    }
}
