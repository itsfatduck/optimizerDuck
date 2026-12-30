using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using optimizerDuck.Common.Extensions;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.UI.Pages.Customize.Categories;
using Wpf.Ui.Controls;

namespace optimizerDuck.Domain.Customize.Categories;

[CustomizeCategory(PageType = typeof(DesktopFeatureCategory))]
public class Desktop : LocalizedObject, ICustomizeCategory
{
    private enum Sections
    {
        Icons,
        Behaviors,
    }

    public string Name => Loc.Instance[$"Customize.{nameof(Desktop)}.Name"];
    public string Description => Loc.Instance[$"Customize.{nameof(Desktop)}.Description"];
    public SymbolRegular Icon { get; init; } = SymbolRegular.ViewDesktop24;
    public CustomizeOrder Order { get; init; } = CustomizeOrder.Desktop;
    public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Laptop24)]
    public class ShowThisPc : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.DesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
                    Name = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
                    OnValues = [0],
                    OffValues = [1],
                    // Windows states only the icons it hides, and it never placed This PC on
                    // the desktop by default, so an absent value means hidden.
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Delete24)]
    public class ShowRecycleBin : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.DesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
                    Name = "{645FF040-5081-101B-9F08-00AA002F954E}",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Folder24)]
    public class ShowUserFiles : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.DesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
                    Name = "{59031a47-3f72-44a7-89c5-5595fe6b30ee}",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Desktop24)]
    public class ShowNetwork : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.DesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
                    Name = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Grid24)]
    public class ShowControlPanel : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope => CustomizeRefreshScope.DesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path =
                        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel",
                    Name = "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 1,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Icons), Icon = SymbolRegular.Desktop24)]
    public class ShowDesktopIcons : BaseCustomizeSetting
    {
        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.HideDesktopIcons;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [
                new()
                {
                    Path = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    Name = "HideIcons",
                    OnValues = [0],
                    OffValues = [1],
                    DefaultValue = 0,
                },
            ];
    }

    [CustomizeSetting(Section = nameof(Sections.Behaviors), Icon = SymbolRegular.ArrowForward24)]
    public class ShortcutArrow : BaseCustomizeSetting
    {
        private const string IconResource = "Icons.blank.ico";
        private const string LegacyIcon = @"%windir%\System32\shell32.dll,-50";
        private const string AlternateIcon = @"%windir%\System32\shell32.dll,50";

        internal string RegistryPath { get; init; } =
            @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";

        internal string IconPath { get; init; } =
            Path.Combine(Shared.AssetsDirectory, nameof(Desktop), "blank.ico");

        private enum Overlay
        {
            Default,
            Packaged,
            Legacy,
            ExternalHidden,
            Conflict,
            Unreadable,
        }

        protected override CustomizeRefreshScope RefreshScope =>
            CustomizeRefreshScope.Associations | CustomizeRefreshScope.PolicyUpdate;

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() => [RegistryPath];

        private Overlay Identify(RegistryValueRead current)
        {
            if (current.State == RegistryReadState.Missing)
                return Overlay.Default;
            if (current.State == RegistryReadState.Error)
                return Overlay.Unreadable;
            if (current.Matches(IconPath, RegistryValueKind.String))
                return Overlay.Packaged;
            if (current.Matches(LegacyIcon, RegistryValueKind.String))
                return Overlay.Legacy;

            // Older releases recognized both shell32 indices but wrote only -50 as REG_SZ.
            if (
                current.Value is string location
                && (
                    location.Equals(AlternateIcon, StringComparison.OrdinalIgnoreCase)
                    || location.Equals(LegacyIcon, StringComparison.OrdinalIgnoreCase)
                )
            )
                return Overlay.ExternalHidden;

            return Overlay.Conflict;
        }

        public override Task<bool> GetStateAsync()
        {
            var overlay = Identify(RegistryService.ReadValue(new RegistryItem(RegistryPath, "29")));
            return Task.FromResult(
                overlay switch
                {
                    Overlay.Default => true,
                    // A missing icon must not prevent the user from restoring the default arrow.
                    Overlay.Legacy or Overlay.ExternalHidden or Overlay.Packaged => false,
                    Overlay.Unreadable => throw new IOException(
                        $"Failed to read registry value {RegistryPath}\\29."
                    ),
                    _ => throw new InvalidDataException(
                        Loc.Instance["Customize.Error.OverrideConflict"]
                    ),
                }
            );
        }

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            OpResult Fail(string key)
            {
                var error = Loc.Instance[key];
                call.Changes.Add(
                    ServiceStrings.RegistryName,
                    $@"{RegistryPath}\29",
                    false,
                    error: error
                );
                return OpResult.Fail(error);
            }

            call.CancellationToken.ThrowIfCancellationRequested();
            if (value is not bool isOn)
                return Fail("Customize.Snackbar.ApplyFailed.Title");

            var item = new RegistryItem(RegistryPath, "29", IconPath);
            var current = RegistryService.ReadValue(item, call.Logger);
            var overlay = Identify(current);
            if (overlay == Overlay.Unreadable)
                return Fail("Customize.Snackbar.ApplyFailed.Title");
            if (overlay == Overlay.Conflict || (isOn && overlay == Overlay.ExternalHidden))
                return Fail("Customize.Error.OverrideConflict");

            var visible = overlay == Overlay.Default;
            if (isOn == visible)
            {
                if (overlay == Overlay.Packaged && !VerifyIcon())
                    return Fail("Customize.Error.ShortcutIcon");

                call.Changes.AddSkip(ServiceStrings.RegistryName, $@"{RegistryPath}\29");
                return OpResult.Success();
            }

            if (!isOn && !VerifyIcon(prepare: true))
                return Fail("Customize.Error.ShortcutIcon");

            var result = isOn
                ? RegistryService.DeleteValueIfMatches(
                    call,
                    new RegistryItem(RegistryPath, "29", current.Value, current.Kind)
                )
                : RegistryService.WriteIfMissing(call, item);

            if (NeedsPostAction && call.Changes.HasConfirmedMutation)
                await ExecutePostActionAsync();
            if (!result.Ok)
                return result;

            var after = RegistryService.ReadValue(item, call.Logger);
            if (
                isOn
                    ? after.State != RegistryReadState.Missing
                    : !after.Matches(item.Value, item.Kind)
            )
                return Fail("Customize.Snackbar.ApplyFailed.Title");

            return isOn || VerifyIcon() ? result : Fail("Customize.Error.ShortcutIcon");
        }

        private bool VerifyIcon(bool prepare = false)
        {
            try
            {
                if (prepare && !File.Exists(IconPath))
                {
                    var temp = $"{IconPath}.{Guid.NewGuid():N}";
                    try
                    {
                        if (!EmbeddedResourceHelper.TryExtract(IconResource, temp))
                            return false;

                        File.Move(temp, IconPath);
                    }
                    finally
                    {
                        File.Delete(temp);
                    }
                }

                using var embedded = typeof(ShortcutArrow).Assembly.GetManifestResourceStream(
                    $"optimizerDuck.Resources.Embedded.{IconResource}"
                );
                using var icon = File.OpenRead(IconPath);
                return embedded is not null
                    && icon.Length == embedded.Length
                    && SHA256.HashData(icon).AsSpan().SequenceEqual(SHA256.HashData(embedded));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
