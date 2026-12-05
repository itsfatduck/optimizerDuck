using Microsoft.Win32;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.UI;
using optimizerDuck.UI.Pages.Optimize.Categories;

namespace optimizerDuck.Domain.Optimizations.Categories;

[OptimizationCategory(typeof(UserExperienceOptimizerPage))]
public class UserExperience() : OptimizationCategoryBase(OptimizationCategoryOrder.UserExperience)
{
    [Optimization(
        Id = "6B1D8E4A-3C7F-4A2E-9D5B-1E8F3A6C9D07",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System | OptimizationTags.Performance
    )]
    public sealed class DisableExplorerStartupDelay : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize",
                "StartupDelayInMSec",
                0
            ),
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize",
                "WaitForIdleState",
                0
            ),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Performance)],
                Sources =
                [
                    Source(
                        "Windows 11 startup app auto-launch delay - Microsoft Japan Windows Support Blog",
                        "https://jpwinsup.github.io/blog/2025/11/13/Performance/SlowResponse/AutoRunDelayOnWin11/"
                    ),
                ],
                RequiresRestart = RestartRequirement.SignOut,
            };
    }

    [Optimization(
        Id = "2E9F4C7B-8A1D-4E6F-B3C5-9D2A7E4B8F08",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Latency | OptimizationTags.Visual
    )]
    public sealed class ReduceMenuShowDelay : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [new(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0")];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Latency)],
                Sources =
                [
                    Source(
                        "MenuShowDelay - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-2000-server/cc978617(v=technet.10)"
                    ),
                    Source(
                        "SPI_SETMENUSHOWDELAY (SystemParametersInfo) - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow#spi_setmenushowdelay"
                    ),
                ],
                RequiresRestart = RestartRequirement.SignOut,
            };
    }

    [Optimization(
        Id = "31A6274C-AD37-4FFA-A32E-727FB71AD085",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Privacy | OptimizationTags.Visual | OptimizationTags.Windows11Only,
        Condition = typeof(Windows11_22H2OrGreaterCondition)
    )]
    public sealed class DisableStartRecommended : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedSection", 1),
            new(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedSection", 1),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Clutter), Improves(ImpactArea.Privacy)],
                Sources =
                [
                    Source(
                        "HideRecommendedSection Start Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-start#hiderecommendedsection"
                    ),
                ],
                RequiresRestart = RestartRequirement.Explorer,
            };
    }

    [Optimization(
        Id = "B36652B1-D094-4D39-BEB8-7961E6094A2E",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Visual | OptimizationTags.Privacy
    )]
    public sealed class DisableSettings365Ads : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent",
                "DisableConsumerAccountStateContent",
                1
            ),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Clutter), Improves(ImpactArea.Privacy)],
                Sources =
                [
                    Source(
                        "DisableConsumerAccountStateContent Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-experience#disableconsumeraccountstatecontent"
                    ),
                    Source(
                        "CloudContent policy settings (DisableConsumerAccountStateContent) - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/previous-versions/managed-desktop/references/windows-11-policy-settings"
                    ),
                ],
            };
    }

    [Optimization(
        Id = "A3D1E8F2-7B4C-4A5D-9E62-8F3A1B7C4D59",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System | OptimizationTags.Performance | OptimizationTags.Visual
    )]
    public sealed class DisableVisualEffects : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects",
                "VisualFXSetting",
                3
            ),
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                "TaskbarAnimations",
                0
            ),
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                "ListviewShadow",
                0
            ),
            new(
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency",
                0
            ),
            new(@"HKCU\Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Performance), Costs(ImpactArea.Features)],
                Sources =
                [
                    Source(
                        "Client Area Animation Parameter - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/win32/winauto/client-area-animation"
                    ),
                    Source(
                        "SPI_SETCLIENTAREAANIMATION (SystemParametersInfo) - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow#SPI_SETCLIENTAREAANIMATION"
                    ),
                ],
                RequiresRestart = RestartRequirement.Explorer,
            };
    }

    [Optimization(
        Id = "950cd979-7483-400b-a207-abd4741a1270",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System
            | OptimizationTags.Performance
            | OptimizationTags.Latency
            | OptimizationTags.Privacy
    )]
    public sealed class DisableStartMenuWebSearch : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
            BuildRegistryItems(Shared.IsWindows11OrGreater, Shared.IsWindows11_26H2OrGreater);

        internal static RegistryItem[] BuildRegistryItems(
            bool isWindows11OrGreater,
            bool isWindows11_26H2OrGreater
        )
        {
            if (isWindows11_26H2OrGreater)
            {
                return
                [
                    new(
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\SearchSettings",
                        "IsGlobalWebSearchProviderToggleEnabled",
                        0
                    ),
                ];
            }

            List<RegistryItem> items = [];

            if (!isWindows11OrGreater)
            {
                items.Add(
                    new(
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search",
                        "BingSearchEnabled",
                        0
                    )
                );
            }

            items.AddRange([
                new(
                    @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search",
                    "ConnectedSearchUseWeb",
                    0
                ),
                new(
                    @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search",
                    "DisableWebSearch",
                    1
                ),
            ]);

            return [.. items];
        }

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Latency),
                    Improves(ImpactArea.Privacy),
                    Costs(ImpactArea.Features),
                ],
                Sources =
                [
                    Source(
                        "DoNotUseWebResults Search Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-search#donotusewebresults"
                    ),
                ],
                RequiresRestart = RestartRequirement.Explorer,
                SetsGroupPolicy = true,
            };
    }

    [Optimization(
        Id = "E4B82C1D-7F39-4E6A-9B5C-1D4A8F2E6C09",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.Privacy | OptimizationTags.Visual
    )]
    public sealed class DisableExplorerSearchHistory : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKCU\Software\Policies\Microsoft\Windows\Explorer",
                "DisableSearchBoxSuggestions",
                1
            ),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Privacy), Improves(ImpactArea.Clutter)],
                Sources =
                [
                    Source(
                        "DisableSearchBoxSuggestions Explorer Policy - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-windowsexplorer#disablesearchboxsuggestions"
                    ),
                ],
                RequiresRestart = RestartRequirement.Explorer,
                SetsGroupPolicy = true,
            };
    }

    [Optimization(
        Id = "606EE6AF-02A1-45A9-8323-78EDB736E60F",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System | OptimizationTags.Privacy | OptimizationTags.Visual
    )]
    public sealed class DisableStoreOpenWith : DeclarativeOptimization
    {
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Explorer", "NoUseStoreOpenWith", 1),
            new(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\Explorer", "NoUseStoreOpenWith", 1),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts =
                [
                    Improves(ImpactArea.Privacy),
                    Improves(ImpactArea.Clutter),
                    Costs(ImpactArea.Features),
                ],
                Sources =
                [
                    Source(
                        "ShellNoUseStoreOpenWith Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-icm#shellnousestoreopenwith_1"
                    ),
                    Source(
                        "Exclude an Application from the Open With Dialog - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/win32/shell/how-to-exclude-an-application-from-the-open-with-dialog-box-for-unassociated-file-types"
                    ),
                ],
                RequiresRestart = RestartRequirement.Explorer,
                SetsGroupPolicy = true,
            };
    }

    [Optimization(
        Id = "3F8B91D2-6A47-4E05-9C2B-E70D14F8A5C6",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.System | OptimizationTags.Network
    )]
    public sealed class MaximizeUpdatePauseLimit : DeclarativeOptimization
    {
        // 3640 days (520 weeks, ~10 years): exact multiple of 7 so the Settings pause dropdown
        // populates cleanly without the date-math overflow / UI hang caused by 0xFFFFFFFF.
        protected override RegistryItem[] RegistryItems { get; } =
        [
            new(
                @"HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings",
                "FlightSettingsMaxPauseDays",
                3640,
                RegistryValueKind.DWord
            ),
        ];

        public override OptimizationMetadata Metadata { get; } =
            new()
            {
                Impacts = [Improves(ImpactArea.Stability), Costs(ImpactArea.Security)],
                Sources =
                [
                    Source(
                        "Pause updates in Windows - Microsoft Support",
                        "https://support.microsoft.com/en-us/windows/deployment/updates-lifecycle/pause-updates-in-windows"
                    ),
                    Source(
                        "SetMaxPauseDays Update Policy CSP - Microsoft Learn",
                        "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-update#setmaxpausedays"
                    ),
                ],
            };
    }
}
