using System.Collections.ObjectModel;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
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

[CustomizeCategory(PageType = typeof(PreferencesFeatureCategory))]
public class Preferences : LocalizedObject, ICustomizeCategory
{
    internal enum Sections
    {
        Taskbar,
        Appearance,
        Explorer,
        Windows,
        Notifications,
    }

    public string Name => Loc.Instance[$"Customize.{nameof(Preferences)}.Name"];
    public string Description => Loc.Instance[$"Customize.{nameof(Preferences)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.Color24;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.UserExperience;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];

    [CustomizeSetting(
        Section = nameof(Sections.Taskbar),
        Icon = SymbolRegular.TextAlignDistributedEvenly24,
        Condition = typeof(Windows11Condition)
    )]
    public class TaskbarAlignment : BaseCustomizeSetting
    {
        private const string RegPath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        private const string RegName = "TaskbarAl";

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption>? GetOptions() =>
            [
                Option("Center", RegPath, RegName, 1, matchMissingAsDefault: true),
                Option("Left", RegPath, RegName, 0),
            ];

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.AppGeneric24)]
    public class CombineTaskbarButtons : BaseCustomizeSetting
    {
        private const string RegPath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption>? GetOptions() =>
            [
                Option(
                    "Always",
                    0,
                    BindWithDefault(RegPath, "TaskbarGlomLevel", 0),
                    BindWithDefault(RegPath, "MMTaskbarGlomLevel", 0)
                ),
                Option(
                    "WhenFull",
                    1,
                    Bind(RegPath, "TaskbarGlomLevel", 1),
                    Bind(RegPath, "MMTaskbarGlomLevel", 1)
                ),
                Option(
                    "Never",
                    2,
                    Bind(RegPath, "TaskbarGlomLevel", 2),
                    Bind(RegPath, "MMTaskbarGlomLevel", 2)
                ),
            ];

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;
    }

    [CustomizeSetting(
        Section = nameof(Sections.Taskbar),
        Icon = SymbolRegular.Grid24,
        Recommendation = RecommendationState.Off,
        Condition = typeof(Windows11Condition)
    )]
    public class TaskbarWidgets : BaseCustomizeSetting
    {
        private static readonly RegistryItem Policy = new(
            @"HKLM\SOFTWARE\Policies\Microsoft\Dsh",
            "AllowNewsAndInterests"
        );
        private static readonly RegistryToggle Button = new()
        {
            Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            Name = "TaskbarDa",
            DefaultValue = 1,
        };

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

        protected override IEnumerable<RegistryToggle> RegistryToggles => BuildRegistryToggles();

        internal static IReadOnlyList<RegistryToggle> BuildRegistryToggles() => [Button];

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() =>
            [.. base.GetWatchedRegistryPaths(), Policy.Path];

        public override Task<bool> GetStateAsync() =>
            Task.Run(() => ReadState(item => RegistryService.ReadValue(item)));

        internal static bool ReadState(Func<RegistryItem, RegistryValueRead> read) =>
            ReadDWordFlag(read(Policy)) != false
            && ReadDWordFlag(read(new RegistryItem(Button.Path, Button.Name))) != false;

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            if (value is not bool enabled)
                return OpResult.Success();

            var result = WritePreference(
                enabled,
                RegistryService.ReadValue(Policy, call.Logger),
                item => WriteIfAllowed(call, item, Policy)
            );

            if (call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();

            return result;
        }

        internal static OpResult WritePreference(
            bool enabled,
            RegistryValueRead policy,
            Func<RegistryItem, OpResult> write
        )
        {
            if (AllowPolicyError(policy) is { } error)
                return OpResult.Fail(error);

            var value = enabled ? Button.OnValues[0] : Button.OffValues[0];
            return write(new RegistryItem(Button.Path, Button.Name, value, Button.ValueKind));
        }
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.DesktopMac24)]
    public class TaskbarTaskViewButton : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "ShowTaskViewButton",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Taskbar),
        Icon = SymbolRegular.WindowConsole20,
        Recommendation = RecommendationState.On,
        Condition = typeof(Windows11Condition)
    )]
    public class TaskbarEndTask : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings",
                    Name = "TaskbarEndTask",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Appearance), Icon = SymbolRegular.DarkTheme24)]
    public class DarkMode : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.Settings | CustomizeRefreshScope.Theme;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    Name = "AppsUseLightTheme",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    Name = "SystemUsesLightTheme",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Appearance), Icon = SymbolRegular.Color24)]
    public class TransparencyEffects : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    Name = "EnableTransparency",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.SlideTransition24)]
    public class TaskbarAnimations : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "TaskbarAnimations",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Notifications),
        Icon = SymbolRegular.AlertOff24,
        Recommendation = RecommendationState.Off
    )]
    public class ExplorerSyncNotifications : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "ShowSyncProviderNotifications",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Notifications),
        Icon = SymbolRegular.Lightbulb24,
        Recommendation = RecommendationState.Off
    )]
    public class SystemSuggestions : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
                    Name = "SystemPaneSuggestionsEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Notifications), Icon = SymbolRegular.Alert24)]
    public class ToastNotifications : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications",
                    Name = "ToastEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\PushNotifications",
                    Name = "LockScreenToastEnabled",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                    IsOptional = true,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Explorer),
        Icon = SymbolRegular.Table24,
        Condition = typeof(Windows11Condition)
    )]
    public class ExplorerCompactMode : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "UseCompactMode",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Windows),
        Icon = SymbolRegular.Grid24,
        Condition = typeof(Windows11Condition)
    )]
    public class SnapAssistFlyout : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "EnableSnapAssistFlyout",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Explorer), Icon = SymbolRegular.CheckboxChecked24)]
    public class ExplorerItemCheckboxes : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "AutoCheckSelect",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Explorer),
        Icon = SymbolRegular.DocumentText24,
        Recommendation = RecommendationState.On
    )]
    public class ShowFileExtensions : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.ExplorerView;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "HideFileExt",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Explorer),
        Icon = SymbolRegular.FolderProhibited48,
        Recommendation = RecommendationState.On
    )]
    public class ShowHiddenFiles : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.ExplorerView;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "Hidden",
                    OnValues = [1],
                    OffValues = [2],
                    DefaultValue = 2,
                },
            ];
    }

    [CustomizeSetting(
        Section = nameof(Sections.Windows),
        Icon = SymbolRegular.DocumentText24,
        Recommendation = RecommendationState.On
    )]
    public class ClipboardHistory : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Settings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Clipboard",
                    Name = "EnableClipboardHistory",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Windows), Icon = SymbolRegular.CursorClick24)]
    public class WindowShake : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "DisallowShaking",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.Clock24)]
    public class ShowSecondsInSystemClock : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "ShowSecondsInSystemClock",
                    OnValues = [1],
                    OffValues = [0],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Explorer), Icon = SymbolRegular.Folder24)]
    public class LaunchToThisPc : BaseCustomizeSetting
    {
        private const string RegPath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        private const string RegName = "LaunchTo";

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption>? GetOptions() =>
            [Option("ThisPc", RegPath, RegName, 1), Option("QuickAccess", RegPath, RegName, 2)];

        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.Default;
    }

    [CustomizeSetting(
        Section = nameof(Sections.Taskbar),
        Icon = SymbolRegular.Search24,
        Recommendation = RecommendationState.Off
    )]
    public class BingSearch : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings | CustomizeRefreshScope.PolicyUpdate;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            BuildRegistryToggles(Shared.IsWindows11OrGreater, Shared.IsWindows10_2004OrGreater);

        internal static IReadOnlyList<RegistryToggle> BuildRegistryToggles(
            bool isWindows11OrGreater,
            bool isWindows10_2004OrGreater
        )
        {
            // This setting changes the user configuration, not device policy.
            static RegistryToggle CreatePolicyToggle(bool isOptional) =>
                new()
                {
                    Path = @"HKCU\Software\Policies\Microsoft\Windows\Explorer",
                    Name = "DisableSearchBoxSuggestions",
                    // null = policy absent, which keeps Windows default (Bing search on)
                    OnValues = [0, null],
                    OffValues = [1],
                    DefaultValue = 0,
                    IsOptional = isOptional,
                };

            static RegistryToggle CreateLegacySearchToggle(bool isOptional) =>
                new()
                {
                    Path = StartMenuWebSearchRegistry.LegacyPreferenceOff.Path,
                    Name = StartMenuWebSearchRegistry.LegacyPreferenceOff.Name!,
                    // null = value absent, which keeps Windows default (Bing search on)
                    OnValues = [1, null],
                    OffValues = [StartMenuWebSearchRegistry.LegacyPreferenceOff.Value],
                    DefaultValue = 1,
                    ValueKind = StartMenuWebSearchRegistry.LegacyPreferenceOff.Kind,
                    IsOptional = isOptional,
                };

            if (isWindows11OrGreater)
                return [CreatePolicyToggle(isOptional: false)];

            if (isWindows10_2004OrGreater)
                return
                [
                    CreatePolicyToggle(isOptional: false),
                    CreateLegacySearchToggle(isOptional: true),
                ];

            return
            [
                CreateLegacySearchToggle(isOptional: false),
                CreatePolicyToggle(isOptional: true),
            ];
        }
    }

    [CustomizeSetting(
        Section = nameof(Sections.Explorer),
        Icon = SymbolRegular.CursorClick24,
        Recommendation = RecommendationState.On,
        Condition = typeof(Windows11Condition)
    )]
    public class ClassicContextMenu : BaseCustomizeSetting
    {
        internal string RegistryPath { get; init; } =
            @"HKCU\SOFTWARE\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

        private RegistryItem Override => new(RegistryPath + @"\InprocServer32", "", "");

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.Default | CustomizeRefreshScope.PolicyUpdate;

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() => [RegistryPath];

        public override Task<bool> GetStateAsync()
        {
            var item = Override;
            var current = RegistryService.ReadValue(item);
            if (current.State == RegistryReadState.Error)
                throw new System.IO.IOException($"Failed to read registry value {item.Path}.");
            if (current.State == RegistryReadState.Missing)
                return Task.FromResult(false);
            if (!current.Matches(item.Value, item.Kind))
                throw new System.IO.InvalidDataException(
                    Loc.Instance["Customize.Error.OverrideConflict"]
                );

            return Task.FromResult(true);
        }

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            if (value is not bool isOn)
                return OpResult.Fail(Loc.Instance["Customize.Snackbar.ApplyFailed.Title"]);

            var item = Override;
            // The CLSID and its subkeys may belong to other registrations.
            var result = isOn
                ? RegistryService.WriteIfMissing(call, item)
                : RegistryService.DeleteValueIfMatches(call, item);

            if (NeedsPostAction && call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();

            if (!result.Ok)
                return result;

            var current = RegistryService.ReadValue(item, call.Logger);
            var verified = isOn
                ? current.Matches(item.Value, item.Kind)
                : current.State == RegistryReadState.Missing;
            if (verified)
                return result;

            var error = Loc.Instance["Customize.Snackbar.ApplyFailed.Title"];
            call.Changes.Add(ServiceStrings.RegistryName, item.Path, false, error: error);
            return OpResult.Fail(error);
        }
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.Search24)]
    public class SearchBoxTaskbarMode : BaseCustomizeSetting
    {
        private const string RegPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Search";
        private const string RegName = "SearchboxTaskbarMode";

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption>? GetOptions()
        {
            if (Shared.IsWindows11OrGreater)
                return
                [
                    Option("Hidden", RegPath, RegName, 0),
                    Option("Icon", RegPath, RegName, 1),
                    Option("IconAndLabel", RegPath, RegName, 2),
                    Option("SearchBox", RegPath, RegName, 3),
                ];
            return
            [
                Option("Hidden", RegPath, RegName, 0),
                Option("Icon", RegPath, RegName, 1),
                Option("SearchBox", RegPath, RegName, 2),
            ];
        }

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;
    }

    [CustomizeSetting(Section = nameof(Sections.Taskbar), Icon = SymbolRegular.CursorClick24)]
    public class TaskbarLastActiveClick : BaseCustomizeSetting
    {
        private const string RegPath =
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string RegName = "LastActiveClick";

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.TaskbarSettings;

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
