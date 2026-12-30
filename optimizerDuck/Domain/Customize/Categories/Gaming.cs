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

[CustomizeCategory(PageType = typeof(GamingFeatureCategory))]
public class Gaming : LocalizedObject, ICustomizeCategory
{
    private enum Sections
    {
        GameSettings,
        Input,
        Display,
    }

    public string Name => Loc.Instance[$"Customize.{nameof(Gaming)}.Name"];
    public string Description => Loc.Instance[$"Customize.{nameof(Gaming)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.XboxController24;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.Gaming;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];

    [CustomizeSetting(
        Section = nameof(Sections.GameSettings),
        Icon = SymbolRegular.XboxController24,
        Recommendation = RecommendationState.On
    )]
    public class GameMode : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\GameBar",
                    Name = "AllowAutoGameMode",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\GameBar",
                    Name = "AutoGameModeEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.GameSettings),
        Icon = SymbolRegular.XboxConsole24,
        Recommendation = RecommendationState.Off
    )]
    public class GameBar : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\System\GameConfigStore",
                    Name = "GameBarEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\GameBar",
                    Name = "ShowStartupPanel",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                    IsOptional = true,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\GameBar",
                    Name = "UseNexusForGameBarEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                    IsOptional = true,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\GameBar",
                    Name = "GamePanelStartupTipIndex",
                    OnValues = [3],
                    OffValues = [0],
                    DefaultValue = 3,
                    IsOptional = true,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.GameSettings),
        Icon = SymbolRegular.Record24,
        Recommendation = RecommendationState.Off
    )]
    public class BackgroundRecording : BaseCustomizeSetting
    {
        private const string CapturePath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR";
        private const string StorePath = @"HKCU\System\GameConfigStore";
        private static readonly RegistryItem Policy = new(
            @"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR",
            "AllowGameDVR"
        );

        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() =>
            [CapturePath, StorePath, Policy.Path];

        public override Task<bool> GetStateAsync() =>
            Task.Run(() => ReadState(item => RegistryService.ReadValue(item)));

        internal static bool ReadState(Func<RegistryItem, RegistryValueRead> read)
        {
            if (ReadDWordFlag(read(Policy)) == false)
                return false;

            var capture = ReadDWordFlag(read(new RegistryItem(CapturePath, "AppCaptureEnabled")));
            var dvr = ReadDWordFlag(read(new RegistryItem(StorePath, "GameDVR_Enabled")));
            // Fall back to the legacy flag only when the primary preference is absent.
            var history = ReadDWordFlag(
                read(new RegistryItem(CapturePath, "HistoricalCaptureEnabled"))
            )
                ?? ReadDWordFlag(
                    read(new RegistryItem(StorePath, "GameDVR_HistoricalCaptureEnabled"))
                );

            return capture != false && dvr != false && history == true;
        }

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            if (value is not bool enabled)
                return OpResult.Success();

            var result = WritePreferences(
                enabled,
                RegistryService.ReadValue(Policy, call.Logger),
                item => WriteIfAllowed(call, item, Policy)
            );

            if (call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();

            return result;
        }

        internal static OpResult WritePreferences(
            bool enabled,
            RegistryValueRead policy,
            Func<RegistryItem, OpResult> write
        )
        {
            if (AllowPolicyError(policy) is { } error)
                return OpResult.Fail(error);

            var value = enabled ? 1 : 0;
            var history = new RegistryItem(CapturePath, "HistoricalCaptureEnabled", value);
            var legacy = new RegistryItem(StorePath, "GameDVR_HistoricalCaptureEnabled", value);
            RegistryItem[] targets = enabled
                ?
                [
                    new(CapturePath, "AppCaptureEnabled", 1),
                    new(StorePath, "GameDVR_Enabled", 1),
                    history,
                    legacy,
                ]
                : [history, legacy];
            return OpResult.FirstFailure(targets.Select(write).ToList());
        }
    }

    [CustomizeSetting(
        Section = nameof(Sections.Input),
        Icon = SymbolRegular.Cursor24,
        Recommendation = RecommendationState.Off
    )]
    public class MouseAcceleration : BaseCustomizeSetting
    {
        private const string Path = @"HKCU\Control Panel\Mouse";

        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.PolicyUpdate;

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() => [Path];

        public override Task<bool> GetStateAsync() =>
            Task.Run(() => ReadState(item => RegistryService.ReadValue(item)));

        internal static bool ReadState(Func<RegistryItem, RegistryValueRead> read) =>
            read(new RegistryItem(Path, "MouseSpeed")).StringFlags(missing: 0) switch
            {
                0 => false,
                1 or 2 => true,
                _ => throw new IOException("Failed to read a valid mouse acceleration level."),
            };

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            var isOn = value is bool b && b;

            // Batch call: every value is attempted, the first failure is returned.
            var result = RegistryService.Write(
                call,
                new RegistryItem(Path, "MouseSpeed", isOn ? "1" : "0"),
                new RegistryItem(Path, "MouseThreshold1", isOn ? "6" : "0"),
                new RegistryItem(Path, "MouseThreshold2", isOn ? "10" : "0")
            );

            if (NeedsPostAction && call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();

            return result;
        }
    }

    [CustomizeSetting(
        Section = nameof(Sections.Display),
        Icon = SymbolRegular.FullScreenMaximize24,
        Recommendation = RecommendationState.Depends
    )]
    public class FullscreenOptimizations : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\System\GameConfigStore",
                    Name = "GameDVR_DXGIHonorFSEWindowsCompatible",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 0,
                },
                new()
                {
                    Path = @"HKCU\System\GameConfigStore",
                    Name = "GameDVR_FSEBehavior",
                    OnValues = [0],
                    OffValues = [2],
                    DefaultValue = 0,
                },
                new()
                {
                    Path = @"HKCU\System\GameConfigStore",
                    Name = "GameDVR_FSEBehaviorMode",
                    OnValues = [0],
                    OffValues = [2],
                    DefaultValue = 0,
                },
                new()
                {
                    Path = @"HKCU\System\GameConfigStore",
                    Name = "GameDVR_HonorUserFSEBehaviorMode",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Display),
        Icon = SymbolRegular.VideoClip24,
        Recommendation = RecommendationState.On
    )]
    public class HardwareAcceleratedGpuScheduling : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
                    Name = "HwSchMode",
                    OnValues = [2],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Display),
        Icon = SymbolRegular.Layer24,
        Recommendation = RecommendationState.Depends
    )]
    public class MultiPlaneOverlay : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKLM\SOFTWARE\Microsoft\Windows\Dwm",
                    Name = "OverlayTestMode",
                    OnValues = [null, 0],
                    OffValues = [5],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Display),
        Icon = SymbolRegular.Eye24,
        Recommendation = RecommendationState.Depends,
        Condition = typeof(NvidiaGpuCondition)
    )]
    public class DlssIndicator : BaseCustomizeSetting
    {
        private const string RegPath = @"HKLM\SOFTWARE\NVIDIA Corporation\Global\NGXCore";

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption> GetOptions() =>
            [
                Option("Off", RegPath, "ShowDlssIndicator", 0),
                Option("DebugOnly", RegPath, "ShowDlssIndicator", 1),
                Option("AllVersions", RegPath, "ShowDlssIndicator", 1024),
            ];
    }
}
