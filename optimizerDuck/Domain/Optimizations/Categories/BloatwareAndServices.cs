using Microsoft.Extensions.Logging;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Pages.Optimize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Optimizations.Categories;

[OptimizationCategory(typeof(BloatwareAndServicesOptimizerPage))]
public class BloatwareAndServices()
    : OptimizationCategoryBase(OptimizationCategoryOrder.BloatwareAndServices)
{
    [Optimization(
        Id = "E3C970B0-129D-4354-BAE4-2732E5BACCF7",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System | OptimizationTags.Disk
    )]
    public class DisablePreinstalledApps : DeclarativeOptimization
    {
        private const string ContentDeliveryPath =
            @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(ContentDeliveryPath, "PreInstalledAppsEnabled", 0),
            new(ContentDeliveryPath, "PreInstalledAppsEverEnabled", 0),
            new(ContentDeliveryPath, "OemPreInstalledAppsEnabled", 0),
            new(ContentDeliveryPath, "SilentInstalledAppsEnabled", 0),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Clutter),
                    Improves(ImpactArea.Storage),
                    Improves(ImpactArea.Privacy),
                ],
                Sources =
                [
                    Source(
                        "AllowWindowsConsumerFeatures Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-experience#allowwindowsconsumerfeatures"
                    ),
                ],
            };
    }

    [Optimization(
        Id = "1D6DCDDC-B7E0-4999-8360-A8EAAD6E136C",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.System | OptimizationTags.Performance | OptimizationTags.Ram
    )]
    public class DisableUnusedLegacyServices : DeclarativeOptimization
    {
        // Strictly DowngradeOnly and disjoint from Telemetry, Error Reporting, Location,
        // Search Indexing, and optional hardware features.
        protected override ServiceItem[] Services { get; } =
        [
            ServiceItem.Disable("Fax"),
            ServiceItem.Disable("RemoteRegistry"),
            ServiceItem.Disable("RetailDemo"),
            ServiceItem.Disable("AJRouter"),
            ServiceItem.Disable("shpamsvc"),
            ServiceItem.Disable("AppVClient"),
            ServiceItem.Disable("AssignedAccessManagerSvc"),
            ServiceItem.Disable("DialogBlockingService"),
            ServiceItem.Disable("UevAgentService"),
            ServiceItem.Disable("NetTcpPortSharing"),
            ServiceItem.Disable("RemoteAccess"),
            ServiceItem.Manual("CscService"),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Performance),
                    Improves(ImpactArea.Memory),
                    Improves(ImpactArea.Security),
                ],
                Sources =
                [
                    Source(
                        "Guidance on disabling Windows system services - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services#system-services"
                    ),
                    Source(
                        "Security guidelines for disabling system services - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server#remote-registry"
                    ),
                ],
                RequiresRestart = RestartRequirement.Reboot,
            };
    }

    [Optimization(
        Id = "F85534F4-EDDF-471E-B8A4-7A174584B178",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.System | OptimizationTags.Performance | OptimizationTags.Ram
    )]
    public class DisableOptionalFeatureServices : BaseOptimization, IConfigurableOptimization
    {
        private sealed record FeatureServiceGroup(
            string Key,
            SymbolRegular Icon,
            ServiceItem[] Services
        );

        private static readonly FeatureServiceGroup[] Groups =
        [
            new(
                "DisablePrinting",
                SymbolRegular.Print24,
                [ServiceItem.Disable("Spooler"), ServiceItem.Disable("PrintNotify")]
            ),
            new(
                "DisableBluetooth",
                SymbolRegular.Bluetooth24,
                [
                    ServiceItem.Disable("bthserv"),
                    ServiceItem.Disable("BthAvctpSvc"),
                    ServiceItem.Disable("BTAGService"),
                    ServiceItem.Disable("BthHFSrv"),
                ]
            ),
            new(
                "DisableXbox",
                SymbolRegular.Games24,
                [
                    ServiceItem.Disable("XblAuthManager"),
                    ServiceItem.Disable("XblGameSave"),
                    ServiceItem.Disable("XboxGipSvc"),
                    ServiceItem.Disable("XboxNetApiSvc"),
                ]
            ),
            new(
                "DisableLanSharing",
                SymbolRegular.Share24,
                [
                    ServiceItem.Disable("LanmanServer"),
                    ServiceItem.Disable("FDResPub"),
                    ServiceItem.Disable("fdPHost"),
                    ServiceItem.Disable("SSDPSRV"),
                    ServiceItem.Disable("upnphost"),
                    ServiceItem.Disable("WMPNetworkSvc"),
                ]
            ),
            new(
                "DisableBiometrics",
                SymbolRegular.Fingerprint24,
                [ServiceItem.Disable("WbioSrvc")]
            ),
            new(
                "DisableRemoteDesktop",
                SymbolRegular.Desktop24,
                [
                    ServiceItem.Disable("TermService"),
                    ServiceItem.Disable("UmRdpService"),
                    ServiceItem.Disable("SessionEnv"),
                ]
            ),
        ];

        public bool RequiresAtLeastOneSelection => true;

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Memory),
                    Improves(ImpactArea.Performance),
                    Costs(ImpactArea.Features),
                ],
                Sources =
                [
                    Source(
                        "Guidance on disabling Windows system services - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services#system-services"
                    ),
                    Source(
                        "Security guidelines for disabling system services - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server"
                    ),
                    Source(
                        "KB5005010: Restricting printer driver installation (Print Spooler) - Microsoft Support",
                        "https://support.microsoft.com/en-us/servicing/os/windows/2021/07/kb5005010-restricting-installation-of-new-printer-drivers-after-applying-the-july-6-2021-updates"
                    ),
                ],
                RequiresRestart = RestartRequirement.Reboot,
            };

        public IReadOnlyList<OptimizationOption> GetOptions(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? previousSelections = null
        ) =>
            BuildOptions(previousSelections, services =>
                StateProbe.ServicesAtLeast(services) == true
            );

        internal IReadOnlyList<OptimizationOption> BuildOptions(
            IReadOnlyDictionary<string, string>? previousSelections,
            Func<ServiceItem[], bool>? alreadySet = null
        ) =>
            [
                .. Groups.Select(group =>
                    ToggleOption(
                        group.Key,
                        previousSelections.GetBool(group.Key, false),
                        alreadySet?.Invoke(group.Services) == true,
                        group.Icon
                    )
                ),
            ];

        internal static (
            IReadOnlyDictionary<string, string> Owned,
            IReadOnlySet<string> Unrecorded,
            bool Incomplete
        ) GetOwnedOptions(RevertStepData?[] steps)
        {
            var owned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var unrecorded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var incomplete = false;
            foreach (var step in steps)
            {
                if (step is null)
                    continue;

                // Each entry repeats the entire request, including skipped and since-reverted groups.
                var key = GetServiceOptionKey(step);
                if (
                    key is not null
                    && step.OptionBatch is { Options.Count: > 0 } batch
                    && batch.Id != Guid.Empty
                    && batch.Options.GetBool(key)
                )
                {
                    owned[key] = "true";
                    continue;
                }

                incomplete = true;
                if (key is not null)
                    unrecorded.Add(key);
            }
            unrecorded.ExceptWith(owned.Keys);
            return (owned, unrecorded, incomplete);
        }

        private static string? GetServiceOptionKey(RevertStepData step)
        {
            if (step.Type != "Service" || step.Data is null)
                return null;

            string name;
            try
            {
                name = ServiceRevertStep.FromData(step.Data).ServiceName;
            }
            catch (Exception ex)
                when (ex is FormatException or InvalidOperationException or ArgumentException)
            {
                return null;
            }

            return Array
                .Find(Groups, group =>
                    group.Services.Any(service =>
                        string.Equals(service.Name, name, StringComparison.OrdinalIgnoreCase)
                    )
                )
                ?.Key;
        }

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        )
        {
            if (appliedOptions is null)
                return Task.FromResult<bool?>(null);

            var selectedServices = Groups
                .Where(g => appliedOptions.GetBool(g.Key))
                .SelectMany(g => g.Services)
                .ToArray();

            return Task.FromResult(
                selectedServices.Length == 0 ? null : StateProbe.ServicesAtLeast(selectedServices)
            );
        }

        public override async Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            var selectedServices = Groups
                .Where(g => context.Options.GetBool(g.Key))
                .SelectMany(g => g.Services)
                .ToList();

            if (selectedServices.Count == 0)
            {
                context.Changes.AddSkip(
                    ServiceStrings.ServiceName,
                    Loc.Instance[$"{Prefix}.NoSelection"]
                );
                return context.Changes.ToApplyResult();
            }

            await ServiceProcessService.ChangeServiceStartupTypeAsync(
                context,
                selectedServices,
                progress
            );
            context.Logger.LogInformation(
                "Configured {Count} optional feature services",
                selectedServices.Count
            );
            return context.Changes.ToApplyResult();
        }
    }

    [Optimization(
        Id = "A08AC843-C98F-497F-8ADD-47E8C14C20B2",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.Disk | OptimizationTags.Performance | OptimizationTags.Ram
    )]
    public class DisableSearchIndexing : DeclarativeOptimization
    {
        protected override ServiceItem[] Services { get; } = [ServiceItem.Disable("WSearch")];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                RequiresRestart = RestartRequirement.Reboot,
                Impacts =
                [
                    Improves(ImpactArea.Storage),
                    Improves(ImpactArea.Performance),
                    Costs(ImpactArea.Features),
                ],
                Sources =
                [
                    Source(
                        "Search indexing in Windows - Microsoft Support",
                        "https://support.microsoft.com/en-us/windows/experience/performance-optimization/search-indexing-in-windows"
                    ),
                    Source(
                        "Windows Search (WSearch) service - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/iot/iot-enterprise/optimize/services#system-services"
                    ),
                ],
            };
    }

    [Optimization(
        Id = "B6280756-2414-47F3-9B7A-DE3E2EE9A28D",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Ram | OptimizationTags.Power | OptimizationTags.System
    )]
    public class DisableEdgeBackground : DeclarativeOptimization
    {
        private const string EdgePolicyPath = @"HKLM\SOFTWARE\Policies\Microsoft\Edge";

        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(EdgePolicyPath, "StartupBoostEnabled", 0),
            new(EdgePolicyPath, "BackgroundModeEnabled", 0),
        ];

        protected override ServiceItem[] Services { get; } =
        [ServiceItem.Manual("edgeupdate"), ServiceItem.Manual("edgeupdatem")];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Memory), Improves(ImpactArea.Power)],
                Sources =
                [
                    Source(
                        "StartupBoostEnabled Policy - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/startupboostenabled"
                    ),
                    Source(
                        "BackgroundModeEnabled Policy - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/backgroundmodeenabled"
                    ),
                ],
            };
    }
}
