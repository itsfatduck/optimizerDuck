using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Pages.Optimize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Optimizations.Categories;

[OptimizationCategory(typeof(PowerManagementOptimizerPage))]
public class PowerManagement() : OptimizationCategoryBase(OptimizationCategoryOrder.Power)
{
    [Optimization(
        Id = "C7A97DDE-6631-48BF-A0A8-590D447A81AB",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.System | OptimizationTags.Power | OptimizationTags.Disk
    )]
    public class DisableHibernateAndFastStartup : BaseOptimization, IConfigurableOptimization
    {
        private const string OptionKeyMode = "Mode";
        internal const string ModeFastStartupOnly = "FastStartupOnly";
        internal const string ModeDisableAll = "DisableAll";

        private static readonly RegistryItem FastStartupItem = new(
            @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power",
            "HiberbootEnabled",
            0
        );

        private static readonly RegistryItem FastStartupPolicy = new(
            @"HKLM\SOFTWARE\Policies\Microsoft\Windows\System",
            "HiberbootEnabled"
        );

        private static string DefaultModeFor(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? previousSelections
        ) =>
            previousSelections.GetString(OptionKeyMode) switch
            {
                ModeDisableAll => ModeDisableAll,
                _ when previousSelections is not { Count: > 0 }
                        && snapshot.Windows.DeviceKind == DeviceKind.Desktop => ModeDisableAll,
                _ => ModeFastStartupOnly,
            };

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Storage),
                    Improves(ImpactArea.Stability),
                    Costs(ImpactArea.Power),
                ],
                Sources =
                [
                    Source(
                        "Updates may not install with Fast Startup - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/troubleshoot/windows-client/setup-upgrade-and-drivers/updates-not-install-with-fast-startup"
                    ),
                    Source(
                        "Hiberboot Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-wininit#hiberboot"
                    ),
                    Source(
                        "powercfg /hibernate - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options#option_hibernate"
                    ),
                ],
                RequiresRestart = RestartRequirement.Reboot,
            };

        public IReadOnlyList<OptimizationOption> GetOptions(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? previousSelections = null
        ) =>
            [
                SingleChoiceOption(
                    OptionKeyMode,
                    DefaultModeFor(snapshot, previousSelections),
                    ModeFastStartupOnly,
                    ModeDisableAll
                ) with
                {
                    Icon = SymbolRegular.Power24,
                },
            ];

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                ProbeMode(appliedOptions, HibernationService.IsHibernationFilePresent(), item =>
                    RegistryService.ReadValue(item)
                )
            );

        internal static bool? ProbeMode(
            IReadOnlyDictionary<string, string>? appliedOptions,
            bool? hiberPresent,
            Func<RegistryItem, RegistryValueRead> read
        )
        {
            // Without a saved choice, AlreadyOptimal hides the picker for both modes.
            var mode = appliedOptions.GetString(OptionKeyMode);
            if (appliedOptions is null || mode == ModeDisableAll)
                return !hiberPresent;

            if (mode != ModeFastStartupOnly || hiberPresent is null)
                return null;
            if (hiberPresent is false)
                return true;

            switch (FastStartupRequired(read(FastStartupPolicy)))
            {
                case true:
                    return false;
                case null:
                    return null;
            }

            var local = read(FastStartupItem);
            return local.State == RegistryReadState.Missing ? false : !ReadFlag(local);
        }

        private static bool? FastStartupRequired(RegistryValueRead policy) =>
            policy.State == RegistryReadState.Missing ? false : ReadFlag(policy);

        private static bool? ReadFlag(RegistryValueRead value) =>
            value switch
            {
                (RegistryReadState.Present, RegistryValueKind.DWord, 0) => false,
                (RegistryReadState.Present, RegistryValueKind.DWord, 1) => true,
                _ => null,
            };

        private static string? PolicyError(RegistryValueRead policy) =>
            FastStartupRequired(policy) switch
            {
                true => Loc.Instance[
                    "Optimizer.PowerManagement.DisableHibernateAndFastStartup.Error.PolicyRequired"
                ],
                null => Loc.Instance[
                    "Optimizer.PowerManagement.DisableHibernateAndFastStartup.Error.PolicyUnknown"
                ],
                false => null,
            };

        private static string ApplyError =>
            Loc.Instance[
                "Optimization.Apply.Error.Failed",
                Loc.Instance["Optimizer.PowerManagement.DisableHibernateAndFastStartup.Name"]
            ];

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Apply(
                context,
                context.Options.GetString(OptionKeyMode),
                HibernationService.IsHibernationFilePresent,
                HibernationService.SetHibernationFile,
                item => RegistryService.ReadValue(item),
                RegistryService.WriteIf
            );

            return Task.FromResult(context.Changes.ToApplyResult());
        }

        internal static OpResult Apply(
            OpCall call,
            string mode,
            Func<bool?> readHibernation,
            Func<bool, HibernationService.HibernationChangeResult> setHibernation,
            Func<RegistryItem, RegistryValueRead> readRegistry,
            Func<OpCall, RegistryItem, Func<string?>, OpResult> writeRegistry
        )
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            if (mode is not (ModeFastStartupOnly or ModeDisableAll))
            {
                call.Changes.Add(
                    ServiceStrings.HibernationName,
                    "Invalid hibernation mode",
                    false,
                    error: ApplyError
                );
                return OpResult.Fail(ApplyError);
            }

            call.Changes.OptionBatch ??= new(
                Guid.NewGuid(),
                new Dictionary<string, string> { [OptionKeyMode] = mode }
            );
            var before = readHibernation();
            if (before is false)
            {
                call.Changes.AddSkip(
                    ServiceStrings.HibernationName,
                    ServiceStrings.HibernationDescriptionDisable,
                    new HibernationDetail { PreviousPresent = false, NewPresent = null }
                );
                call.Logger.LogInformation("Hibernation already disabled, skipping");
                return OpResult.Success();
            }

            if (before is null)
                return Fail(ApplyError, ServiceStrings.HibernationErrorReadFailed);

            if (mode == ModeFastStartupOnly)
                return writeRegistry(call, FastStartupItem, () =>
                {
                    if (readHibernation() is not true)
                        return ApplyError;
                    if (PolicyError(readRegistry(FastStartupPolicy)) is { } reason)
                        return reason;
                    var local = readRegistry(FastStartupItem);
                    return local.State == RegistryReadState.Missing || ReadFlag(local) is not null
                        ? null
                        : ApplyError;
                });

            if (PolicyError(readRegistry(FastStartupPolicy)) is { } policyError)
                return Fail(policyError);

            var request = setHibernation(false);
            var after = readHibernation();
            var disabled = after is false;
            var revert = after is not true ? new HibernationRevertStep { WasPresent = true } : null;
            var succeeded = request.Succeeded && disabled;
            var error = succeeded ? null : ApplyError;
            var errorDetail = request switch
            {
                { Succeeded: false } => request.ExceptionText
                    ?? ServiceStrings.Format(
                        ServiceStrings.HibernationErrorChangeFailed,
                        $"0x{request.NativeStatus:X8}"
                    ),
                _ => succeeded ? null : ServiceStrings.HibernationErrorVerifyFailed,
            };
            if (!succeeded)
                call.Logger.LogWarning("Hibernation change failed: {Reason}", errorDetail);
            call.Changes.Add(
                ServiceStrings.HibernationName,
                ServiceStrings.HibernationDescriptionDisable,
                succeeded,
                revert,
                error,
                errorDetail,
                succeeded ? null : Retry,
                detail: new HibernationDetail { PreviousPresent = before, NewPresent = after },
                mutationConfirmed: disabled
            );
            return succeeded ? OpResult.Success(revert) : OpResult.Fail(error!, errorDetail);

            Task<OpResult> Retry(OpCall retryCall) =>
                Task.FromResult(
                    Apply(
                        retryCall,
                        mode,
                        readHibernation,
                        setHibernation,
                        readRegistry,
                        writeRegistry
                    )
                );

            OpResult Fail(string message, string? detail = null)
            {
                call.Changes.Add(
                    ServiceStrings.HibernationName,
                    ServiceStrings.HibernationDescriptionDisable,
                    false,
                    error: message,
                    errorDetail: detail,
                    retry: Retry,
                    detail: new HibernationDetail { PreviousPresent = before }
                );
                return OpResult.Fail(message, detail);
            }
        }
    }

    [Optimization(
        Id = "35EE4A79-9D2E-4D45-919E-2EE4922213E4",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Power | OptimizationTags.Network,
        Condition = typeof(ModernStandbyCondition)
    )]
    public class DisableModernStandbyNetworking : DeclarativeOptimization
    {
        private const string PolicyPath =
            @"HKLM\SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9";

        protected override RegistryItem[] RegistryItems { get; } =
        [new(PolicyPath, "ACSettingIndex", 0), new(PolicyPath, "DCSettingIndex", 0)];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Power),
                    Improves(ImpactArea.Privacy),
                    Costs(ImpactArea.Features),
                ],
                Sources =
                [
                    Source(
                        "Allow networking during standby (F15576E8) - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/no-subgroup-settings-allow-networking-during-standby"
                    ),
                    Source(
                        "ACConnectivityInStandby_2 Power Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-power#acconnectivityinstandby_2"
                    ),
                    Source(
                        "DCConnectivityInStandby_2 Power Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-power#dcconnectivityinstandby_2"
                    ),
                    Source(
                        "Modern Standby Network Connectivity - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/modern-standby-network-connectivity"
                    ),
                ],
            };
    }

    internal const string UsbReasonNoDevices = "usb.noDevices";

    [Optimization(
        Id = "805F993F-67F9-4F5A-8606-998EA9087CF0",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.Latency | OptimizationTags.Performance
    )]
    public class DisableUSBPowerSaving : BaseOptimization
    {
        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Latency), Costs(ImpactArea.Power)],
                Sources =
                [
                    Source(
                        "USB Selective Suspend - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/usb-selective-suspend"
                    ),
                ],
            };

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var states = UsbPowerService.Capture();
            return Task.FromResult<bool?>(
                states is { Count: > 0 } ? states.All(state => !state.Enable) : null
            );
        }

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Apply(context, UsbPowerService.Disable);
            return Task.FromResult(context.Changes.ToApplyResult());
        }

        internal static OpResult Apply(
            OpCall call,
            Func<string?, IReadOnlyList<UsbPowerService.HubWrite>?> disable,
            string? instanceName = null
        )
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            var devices = disable(instanceName);
            if (devices is null)
                return RecordFailure(instanceName, null);

            if (devices.Count == 0)
            {
                call.Changes.AddNotApplicable(
                    ServiceStrings.UsbPowerName,
                    ServiceStrings.UsbPowerInfoNoDevices,
                    new UsbPowerDetail { DeviceCount = 0, Reason = UsbReasonNoDevices }
                );
                return OpResult.Success();
            }

            OpResult? firstFailure = null;
            var changed = 0;
            foreach (var device in devices)
            {
                var revert = device.Previous is bool enabled
                    ? new UsbPowerRevertStep
                    {
                        States = [new() { InstanceName = device.InstanceName, Enable = enabled }],
                    }
                    : null;

                if (device.Failed)
                {
                    var failure = RecordFailure(device.InstanceName, revert);
                    firstFailure ??= failure;
                }
                else if (revert is not null)
                {
                    changed++;
                    call.Changes.Add(
                        ServiceStrings.UsbPowerName,
                        ServiceStrings.Format(ServiceStrings.UsbPowerDescriptionDisable, 1),
                        true,
                        revert,
                        detail: new UsbPowerDetail { DeviceCount = 1 }
                    );
                }
            }

            if (firstFailure is not null)
                return firstFailure;

            if (changed == 0)
                call.Changes.AddSkip(
                    ServiceStrings.UsbPowerName,
                    ServiceStrings.UsbPowerInfoAlreadyConfigured,
                    new UsbPowerDetail { DeviceCount = 0 }
                );

            return OpResult.Success();

            OpResult RecordFailure(string? name, UsbPowerRevertStep? revert)
            {
                var error = ServiceStrings.UsbPowerErrorChangeFailed;
                call.Logger.LogWarning(
                    "[USB][FAIL] Could not verify power saving for {Device}",
                    name
                );
                call.Changes.Add(
                    ServiceStrings.UsbPowerName,
                    ServiceStrings.Format(
                        ServiceStrings.UsbPowerDescriptionDisable,
                        name is null ? 0 : 1
                    ),
                    false,
                    revert,
                    error,
                    name,
                    name is null
                        ? null
                        : retryCall => Task.FromResult(Apply(retryCall, disable, name)),
                    mutationConfirmed: false
                );
                return OpResult.Fail(error, name);
            }
        }
    }

    [Optimization(
        Id = "EE71E993-EE41-4449-8856-84B09B2B0C46",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.Latency | OptimizationTags.Performance | OptimizationTags.Power
    )]
    public class InstallOptimizerDuckPowerPlan : BaseOptimization
    {
        private static readonly Guid OptimizerDuckPlanId = Guid.Parse(Shared.PowerPlanGUID);

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Latency),
                    Improves(ImpactArea.Performance),
                    Costs(ImpactArea.Power),
                ],
                Sources =
                [
                    Source(
                        "Processor Power Management Options - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options"
                    ),
                    Source(
                        "Static Configuration Options for Core Parking - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/static-configuration-options-for-core-parking"
                    ),
                    Source(
                        "powercfg /duplicatescheme - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options#option_duplicatescheme"
                    ),
                ],
            };

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(StateProbe.ActivePowerSchemeIs(OptimizerDuckPlanId));
        }

        public override async Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            var powerPlanPath = Path.Combine(
                Shared.AssetsDirectory,
                "PowerPlans",
                "optimizerDuck.pow"
            );
            if (
                !EmbeddedResourceHelper.TryExtract(
                    "PowerPlans.optimizerDuck.pow",
                    powerPlanPath,
                    true
                )
            )
            {
                context.Logger.LogError("Failed to extract embedded power plan");
                return ApplyResult.False(
                    "Failed to extract optimizerDuck power plan from resources."
                );
            }

            context.Logger.LogInformation("Extracted power plan to {Path}", powerPlanPath);

            progress?.Report(
                new ProcessingProgress
                {
                    Message = Loc.Instance[$"{ProgressPrefix}.Importing"],
                    IsIndeterminate = true,
                }
            );

            var install = await PowerPlanChanges.InstallAsync(
                context,
                context.PowerPlans,
                powerPlanPath,
                OptimizerDuckPlanId,
                context.CancellationToken
            );
            var installResult = install.Result;
            var installedId = install.InstalledId;
            var previousId = install.PreviousId;
            if (!installResult.Ok)
            {
                context.Logger.LogError(
                    "Failed to install optimizerDuck power plan: {Error}",
                    installResult.Error ?? "unknown"
                );
                if (previousId is null)
                    return ApplyResult.False(Loc.Instance[$"{ErrorPrefix}.DetectActivePlanFailed"]);
                return ApplyResult.False(
                    Loc.Instance[
                        installedId is null
                            ? $"{ErrorPrefix}.ImportFailed"
                            : $"{ErrorPrefix}.ActivateFailed"
                    ]
                );
            }

            context.Logger.LogInformation("Installed optimizerDuck power plan successfully!");
            return context.Changes.ToApplyResult();
        }
    }

    [Optimization(
        Id = "D2392F86-2B35-4BA2-939B-6FF38EE18EE6",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.Power | OptimizationTags.Performance | OptimizationTags.System
    )]
    public class DisablePowerSaving : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling",
                "PowerThrottlingOff",
                1
            ),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Performance), Costs(ImpactArea.Power)],
                Sources =
                [
                    Source(
                        "PowerThrottlingTurnOff Power Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-power#powerthrottlingturnoff"
                    ),
                    Source(
                        "Quality of Service (EcoQoS) - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/win32/procthread/quality-of-service"
                    ),
                ],
                RequiresRestart = RestartRequirement.Reboot,
            };
    }
}
