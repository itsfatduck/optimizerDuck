using System.Collections.ObjectModel;
using System.IO;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Pages.Customize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Customize.Categories;

[CustomizeCategory(PageType = typeof(SystemFeatureCategory))]
public class SystemFeatures : LocalizedObject, ICustomizeCategory
{
    private enum Sections
    {
        Input,
        Power,
        Developer,
        Boot,
        Network,
    }

    public string Name => Loc.Instance[$"Customize.{nameof(SystemFeatures)}.Name"];
    public string Description => Loc.Instance[$"Customize.{nameof(SystemFeatures)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.WindowSettings20;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.System;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];

    [CustomizeSetting(
        Section = nameof(Sections.Input),
        Icon = SymbolRegular.NumberSymbol24,
        Recommendation = RecommendationState.On
    )]
    public class NumLockOnBoot : BaseCustomizeSetting
    {
        private const string PathDefault = @"HKU\.DEFAULT\Control Panel\Keyboard";
        private const string PathCurrent = @"HKCU\Control Panel\Keyboard";
        private const string ValueName = "InitialKeyboardIndicators";

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() =>
            [PathDefault, PathCurrent];

        private const uint NumLock = 2;

        public override Task<bool> GetStateAsync() =>
            Task.Run(() =>
            {
                static uint Read(string path) =>
                    RegistryService
                        .ReadValue(new RegistryItem(path, ValueName))
                        .StringFlags(missing: 0)
                    ?? throw new IOException($"Cannot read {path}:{ValueName}.");

                return (Read(PathDefault) & Read(PathCurrent) & NumLock) != 0;
            });

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            var enabled = value is true;
            var current = RegistryService.WriteStringFlag(
                call,
                new RegistryItem(PathCurrent, ValueName),
                NumLock,
                enabled,
                missing: 0
            );
            var atLogon = RegistryService.WriteStringFlag(
                call,
                new RegistryItem(PathDefault, ValueName),
                NumLock,
                enabled,
                missing: 0
            );

            if (NeedsPostAction && call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();

            return current.Ok ? atLogon : current;
        }
    }

    #region Boot

    [CustomizeSetting(Section = nameof(Sections.Boot), Icon = SymbolRegular.Info24)]
    public class VerboseStatus : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
                    Name = "VerboseStatus",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Boot),
        Icon = SymbolRegular.Clock24,
        Recommendation = RecommendationState.Depends
    )]
    public class UtcHardwareClock : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SYSTEM\CurrentControlSet\Control\TimeZoneInformation",
                    Name = "RealTimeIsUniversal",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    #endregion

    #region Network

    [CustomizeSetting(Section = nameof(Sections.Network), Icon = SymbolRegular.Globe24)]
    public class DisableSmartNameResolution : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SOFTWARE\Policies\Microsoft\Windows NT\DNSClient",
                    Name = "DisableSmartNameResolution",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    #endregion

    #region Developer

    [CustomizeSetting(
        Section = nameof(Sections.Developer),
        Icon = SymbolRegular.DeveloperBoard24,
        Recommendation = RecommendationState.Depends
    )]
    public class DeveloperMode : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock",
                    Name = "AllowDevelopmentWithoutDevLicense",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Developer),
        Icon = SymbolRegular.Shield24,
        Recommendation = RecommendationState.Depends
    )]
    public class AllowAllTrustedApps : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock",
                    Name = "AllowAllTrustedApps",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Developer),
        Icon = SymbolRegular.Folder24,
        Recommendation = RecommendationState.On
    )]
    public class LongPathsEnabled : BaseCustomizeSetting
    {
        private const string Path = @"HKLM\SYSTEM\CurrentControlSet\Control\FileSystem";

        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = Path,
                    Name = "LongPathsEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    #endregion

    [CustomizeSetting(
        Section = nameof(Sections.Power),
        Icon = SymbolRegular.BatteryCharge24,
        Condition = typeof(BatteryPercentageCondition)
    )]
    public class ShowBatteryPercentage : BaseCustomizeSetting
    {
        private const string RegPath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string RegName = "IsBatteryPercentageEnabled";

        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = RegPath,
                    Name = RegName,
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }
}
