using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Revert.Steps;

namespace optimizerDuck.Test.Domain.Customize;

public sealed class ShellOverrideTests : IDisposable
{
    private readonly string _root = $@"Software\TestOptimizerDuckShell_{Guid.NewGuid():N}";
    private readonly DirectoryInfo _assets = Directory.CreateTempSubdirectory(
        "TestOptimizerDuckShell_"
    );

    private const string ModernServer = @"\{51668040-5e31-4023-bbe3-149163bd80f1}\InprocServer32";
    private string ClassicClsid => _root + @"\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    private string Inproc => ClassicClsid + @"\InprocServer32";

    private TestMenu Menu() =>
        new() { UserClsidRoot = $@"HKCU\{_root}", MachineClsidRoot = $@"HKCU\{_root}\Machine" };

    private TestMenu ModernMenu()
    {
        using var server = Registry.CurrentUser.CreateSubKey(_root + @"\Machine" + ModernServer);
        server.SetValue(
            "",
            Path.Combine(Environment.SystemDirectory, "Windows.UI.FileExplorer.dll"),
            RegistryValueKind.String
        );
        return Menu();
    }

    private TestArrow Arrow() =>
        new()
        {
            RegistryPath = $@"HKCU\{_root}",
            IconPath = Path.Combine(_assets.FullName, "Desktop", "blank.ico"),
        };

    private static OpCall NewCall() => new() { Logger = NullLogger.Instance };

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_root, false);
        _assets.Delete(recursive: true);
    }

    [Fact]
    public async Task ClassicMenu_RoundTrip_ChangesOnlyTheUnnamedString()
    {
        var menu = Menu();
        using var clsid = Registry.CurrentUser.CreateSubKey(ClassicClsid);
        using var sibling = clsid.CreateSubKey("Other");
        using var server = clsid.CreateSubKey("InprocServer32");
        clsid.SetValue("Owner", "other");
        sibling.SetValue("", "keep");
        server.SetValue("ThreadingModel", "Both");
        Assert.False(await menu.GetStateAsync());

        var enable = await menu.ApplyAsync(true, NewCall());
        Assert.True(enable.Ok);
        Assert.Equal("", server.GetValue(""));
        Assert.Equal(RegistryValueKind.String, server.GetValueKind(""));
        Assert.True(await menu.GetStateAsync());
        var repeat = NewCall();
        Assert.True((await menu.ApplyAsync(true, repeat)).Ok);
        Assert.Equal(ChangeKind.Skip, Assert.Single(repeat.Changes.Changes).Kind);

        var disable = await menu.ApplyAsync(false, NewCall());
        Assert.True(disable.Ok);
        var undo = Assert.IsType<RegistryRevertStep>(disable.Revert);
        Assert.Equal("", undo.Name);
        Assert.Equal("", undo.Value);
        Assert.False(await menu.GetStateAsync());
        Assert.Null(server.GetValue(""));
        Assert.Equal("Both", server.GetValue("ThreadingModel"));
        Assert.Equal("keep", sibling.GetValue(""));
        Assert.Equal("other", clsid.GetValue("Owner"));
        Assert.True((await menu.ApplyAsync(false, NewCall())).Ok);
        Assert.Equal(2, menu.RefreshCount);
    }

    [Fact]
    public async Task ClassicMenu_OtherMachineServer_LeavesSecondRegistrationAlone()
    {
        var menu = Menu();
        using var machine = Registry.CurrentUser.CreateSubKey(_root + @"\Machine" + ModernServer);
        machine.SetValue("", @"C:\Other\Windows.UI.FileExplorer.dll");
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        second.SetValue("", "other.dll");

        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        Assert.True(await menu.GetStateAsync());
        Assert.True((await menu.ApplyAsync(false, NewCall())).Ok);
        Assert.Equal("other.dll", second.GetValue(""));
    }

    [Fact]
    public async Task ClassicMenu_UnreadableMachineRegistration_DoesNotFallBackToOneOverride()
    {
        var menu = ModernMenu();
        using var machine = Registry.CurrentUser.CreateSubKey(_root + @"\Machine" + ModernServer);
        await WithDeniedAccessAsync(machine, RegistryRights.QueryValues, async () =>
        {
            await Assert.ThrowsAsync<IOException>(menu.GetStateAsync);
            await AssertProtectedAsync(menu);
        });

        Assert.False(await menu.GetStateAsync());
        Assert.Equal(0, menu.RefreshCount);
    }

    [Fact]
    public async Task ClassicMenu_ModernShell_RefreshesOncePerChangeAndPreservesSiblingValues()
    {
        var menu = ModernMenu();
        using var first = Registry.CurrentUser.CreateSubKey(Inproc);
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        first.SetValue("Owner", "first");
        second.SetValue("ThreadingModel", "Both");

        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        Assert.True(await menu.GetStateAsync());
        Assert.Equal("", first.GetValue(""));
        Assert.Equal("", second.GetValue(""));
        Assert.Equal(RegistryValueKind.String, second.GetValueKind(""));
        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        Assert.Equal(1, menu.RefreshCount);

        var disable = NewCall();
        Assert.True((await menu.ApplyAsync(false, disable)).Ok);
        Assert.Equal(2, disable.Changes.Changes.Count(c => c.Revert is RegistryRevertStep));
        Assert.Null(first.GetValue(""));
        Assert.Null(second.GetValue(""));
        Assert.Equal("first", first.GetValue("Owner"));
        Assert.Equal("Both", second.GetValue("ThreadingModel"));
        Assert.True((await menu.ApplyAsync(false, NewCall())).Ok);
        Assert.Equal(2, menu.RefreshCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClassicMenu_PartialOverride_RepairsOnlyMissingValue(bool firstPresent)
    {
        var menu = ModernMenu();
        using var first = Registry.CurrentUser.CreateSubKey(Inproc);
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        (firstPresent ? first : second).SetValue("", "");
        Assert.False(await menu.GetStateAsync());

        var call = NewCall();
        Assert.True((await menu.ApplyAsync(true, call)).Ok);

        Assert.Single(call.Changes.Changes, c => c.Kind == ChangeKind.Change);
        Assert.Equal("", first.GetValue(""));
        Assert.Equal("", second.GetValue(""));
        Assert.True(await menu.GetStateAsync());
        Assert.Equal(1, menu.RefreshCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClassicMenu_SecondOverrideConflicts_LeavesFirstUntouched(bool firstPresent)
    {
        var menu = ModernMenu();
        using var first = Registry.CurrentUser.CreateSubKey(Inproc);
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        if (firstPresent)
            first.SetValue("", "");
        second.SetValue("", "other.dll");

        await Assert.ThrowsAsync<InvalidDataException>(menu.GetStateAsync);
        await AssertProtectedAsync(menu);

        Assert.Equal(firstPresent ? "" : null, first.GetValue(""));
        Assert.Equal("other.dll", second.GetValue(""));
        Assert.Equal(0, menu.RefreshCount);
    }

    [Fact]
    public async Task ClassicMenu_SecondWriteDenied_RecordsAndRefreshesPartialChange()
    {
        var menu = ModernMenu();
        using var first = Registry.CurrentUser.CreateSubKey(Inproc);
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        var call = NewCall();

        await WithDeniedAccessAsync(second, RegistryRights.SetValue, async () =>
        {
            Assert.False((await menu.ApplyAsync(true, call)).Ok);
        });

        Assert.Equal("", first.GetValue(""));
        Assert.Null(second.GetValue(""));
        Assert.False(await menu.GetStateAsync());
        Assert.Single(call.Changes.Changes, c => c.Revert is RegistryRevertStep);
        Assert.Single(call.Changes.FailedSteps);
        Assert.Equal(1, menu.RefreshCount);

        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        Assert.True(await menu.GetStateAsync());
        Assert.Equal(2, menu.RefreshCount);
    }

    [Fact]
    public async Task ClassicMenu_SecondDeleteDenied_RestoresFirstOverrideForRetry()
    {
        var menu = ModernMenu();
        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        using var second = Registry.CurrentUser.CreateSubKey(_root + ModernServer);
        var call = NewCall();

        await WithDeniedAccessAsync(second, RegistryRights.SetValue, async () =>
        {
            Assert.False((await menu.ApplyAsync(false, call)).Ok);
        });

        Assert.Single(call.Changes.FailedSteps);
        Assert.True(await menu.GetStateAsync());
        Assert.Equal(2, menu.RefreshCount);
        Assert.True((await menu.ApplyAsync(false, NewCall())).Ok);
        Assert.False(await menu.GetStateAsync());
        Assert.Equal(3, menu.RefreshCount);
    }

    [Fact]
    public async Task ClassicMenu_Off_PreservesEmptyPreexistingKeys()
    {
        var menu = Menu();
        using var original = Registry.CurrentUser.CreateSubKey(Inproc);
        Assert.False(await menu.GetStateAsync());

        Assert.True((await menu.ApplyAsync(true, NewCall())).Ok);
        Assert.True((await menu.ApplyAsync(false, NewCall())).Ok);

        using var server = Registry.CurrentUser.OpenSubKey(Inproc);
        Assert.NotNull(server);
        Assert.Equal(0, server.ValueCount);
    }

    [Theory]
    [InlineData(@"C:\Other\server.dll", RegistryValueKind.String)]
    [InlineData(" ", RegistryValueKind.String)]
    [InlineData("", RegistryValueKind.ExpandString)]
    [InlineData(0, RegistryValueKind.DWord)]
    public async Task ClassicMenu_ConflictingRegistration_IsNeitherReplacedNorDeleted(
        object value,
        RegistryValueKind kind
    )
    {
        var menu = Menu();
        Assert.False(await menu.GetStateAsync());
        using var server = Registry.CurrentUser.CreateSubKey(Inproc);
        server.SetValue("", value, kind);

        await Assert.ThrowsAsync<InvalidDataException>(menu.GetStateAsync);
        await AssertProtectedAsync(menu);

        Assert.Equal(value, server.GetValue(""));
        Assert.Equal(kind, server.GetValueKind(""));
        Assert.Equal(0, menu.RefreshCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClassicMenu_RegistrationChangesDuringRefresh_FailsVerification(bool modern)
    {
        var menu = modern ? ModernMenu() : Menu();
        using var server = Registry.CurrentUser.CreateSubKey(
            modern ? _root + ModernServer : Inproc
        );
        menu.OnRefresh = () => server.SetValue("", "new.dll");
        var call = NewCall();

        Assert.False((await menu.ApplyAsync(true, call)).Ok);

        Assert.True(call.Changes.HasConfirmedMutation);
        Assert.Single(call.Changes.FailedSteps);
        Assert.Equal("new.dll", server.GetValue(""));
    }

    [Fact]
    public async Task ShortcutArrow_RoundTrip_VerifiesPackagedIconAndSkipsRepeatedRequests()
    {
        var arrow = Arrow();
        using var icons = Registry.CurrentUser.CreateSubKey(_root);
        icons.SetValue("28", "other.ico");
        Assert.True(await arrow.GetStateAsync());

        Assert.True((await arrow.ApplyAsync(false, NewCall())).Ok);
        Assert.False(await arrow.GetStateAsync());
        Assert.Equal(arrow.IconPath, icons.GetValue("29"));
        Assert.Equal(RegistryValueKind.String, icons.GetValueKind("29"));
        var repeated = NewCall();
        Assert.True((await arrow.ApplyAsync(false, repeated)).Ok);
        Assert.Equal(ChangeKind.Skip, Assert.Single(repeated.Changes.Changes).Kind);

        Assert.True((await arrow.ApplyAsync(true, NewCall())).Ok);
        Assert.True(await arrow.GetStateAsync());
        Assert.True((await arrow.ApplyAsync(true, NewCall())).Ok);
        Assert.Null(icons.GetValue("29"));
        Assert.Equal("other.ico", icons.GetValue("28"));
        Assert.Equal(2, arrow.RefreshCount);
    }

    [Theory]
    [InlineData(@"C:\Other\blank.ico", RegistryValueKind.String)]
    [InlineData(@"C:\Other\transparent.ico", RegistryValueKind.String)]
    [InlineData(@"C:\Other\blankicon.ico", RegistryValueKind.String)]
    [InlineData(@"%windir%\System32\shell32.dll,-51", RegistryValueKind.String)]
    [InlineData("", RegistryValueKind.String)]
    [InlineData(0, RegistryValueKind.DWord)]
    public async Task ShortcutArrow_ForeignValue_IsProtectedBeforeExtraction(
        object value,
        RegistryValueKind kind
    )
    {
        var arrow = Arrow();
        using var icons = Registry.CurrentUser.CreateSubKey(_root);
        Assert.True(await arrow.GetStateAsync());
        icons.SetValue("29", value, kind);

        await Assert.ThrowsAsync<InvalidDataException>(arrow.GetStateAsync);
        await AssertProtectedAsync(arrow);

        Assert.Equal(value, icons.GetValue("29"));
        Assert.Equal(kind, icons.GetValueKind("29"));
        Assert.False(File.Exists(arrow.IconPath));
        Assert.Equal(0, arrow.RefreshCount);
    }

    [Theory]
    [InlineData(@"%windir%\System32\shell32.dll,-50", RegistryValueKind.String, true)]
    [InlineData(@"%windir%\System32\shell32.dll,50", RegistryValueKind.String, false)]
    [InlineData(@"%windir%\System32\shell32.dll,-50", RegistryValueKind.ExpandString, false)]
    [InlineData(@"%WINDIR%\System32\shell32.dll,-50", RegistryValueKind.String, false)]
    public async Task ShortcutArrow_LegacyForms_RestoresOnlyTheValuePreviouslyWritten(
        string value,
        RegistryValueKind kind,
        bool owned
    )
    {
        var arrow = Arrow();
        using var icons = Registry.CurrentUser.CreateSubKey(_root);
        icons.SetValue("29", value, kind);
        Assert.False(await arrow.GetStateAsync());
        Assert.True((await arrow.ApplyAsync(false, NewCall())).Ok);
        Assert.False(File.Exists(arrow.IconPath));

        var result = await arrow.ApplyAsync(true, NewCall());

        Assert.Equal(owned, result.Ok);
        Assert.Equal(
            owned ? null : value,
            icons.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)
        );
        Assert.Equal(owned ? 1 : 0, arrow.RefreshCount);
    }

    [Fact]
    public async Task ShortcutArrow_PackagedPathWithForeignKind_IsNotOwned()
    {
        var arrow = Arrow();
        using var icons = Registry.CurrentUser.CreateSubKey(_root);
        icons.SetValue("29", arrow.IconPath, RegistryValueKind.ExpandString);

        await Assert.ThrowsAsync<InvalidDataException>(arrow.GetStateAsync);
        await AssertProtectedAsync(arrow);

        Assert.Equal(RegistryValueKind.ExpandString, icons.GetValueKind("29"));
        Assert.False(File.Exists(arrow.IconPath));
    }

    [Fact]
    public async Task ShortcutArrow_ExtractionFails_DoesNotRegisterMissingIcon()
    {
        var arrow = Arrow();
        var blocked = Path.GetDirectoryName(arrow.IconPath)!;
        File.WriteAllText(blocked, "keep");
        using var icons = Registry.CurrentUser.CreateSubKey(_root);
        var call = NewCall();

        Assert.False((await arrow.ApplyAsync(false, call)).Ok);

        Assert.False(call.Changes.HasConfirmedMutation);
        Assert.Equal("keep", File.ReadAllText(blocked));
        Assert.Null(icons.GetValue("29"));
        Assert.Equal(0, arrow.RefreshCount);
    }

    [Fact]
    public async Task ShortcutArrow_DamagedIcon_IsNeitherAcceptedNorOverwritten()
    {
        var arrow = Arrow();
        Assert.True((await arrow.ApplyAsync(false, NewCall())).Ok);
        var bytes = File.ReadAllBytes(arrow.IconPath);
        bytes[^1] ^= 1;
        File.WriteAllBytes(arrow.IconPath, bytes);

        Assert.False(await arrow.GetStateAsync());
        Assert.False((await arrow.ApplyAsync(false, NewCall())).Ok);
        Assert.True((await arrow.ApplyAsync(true, NewCall())).Ok);
        Assert.False((await arrow.ApplyAsync(false, NewCall())).Ok);

        Assert.Equal(bytes, File.ReadAllBytes(arrow.IconPath));
        Assert.True(await arrow.GetStateAsync());
    }

    [Fact]
    public async Task ShortcutArrow_IconDisappearsDuringRefresh_FailsVerification()
    {
        var arrow = Arrow();
        arrow.OnRefresh = () => File.Delete(arrow.IconPath);
        var call = NewCall();

        Assert.False((await arrow.ApplyAsync(false, call)).Ok);

        Assert.True(call.Changes.HasConfirmedMutation);
        Assert.Single(call.Changes.FailedSteps);
        Assert.False(await arrow.GetStateAsync());
        Assert.False((await arrow.ApplyAsync(false, NewCall())).Ok);
        Assert.False(File.Exists(arrow.IconPath));
        Assert.True((await arrow.ApplyAsync(true, NewCall())).Ok);
    }

    [Theory]
    [InlineData(true, RegistryRights.QueryValues)]
    [InlineData(true, RegistryRights.SetValue)]
    [InlineData(false, RegistryRights.QueryValues)]
    [InlineData(false, RegistryRights.SetValue)]
    public async Task ShellOverride_DeniedAccess_IsNotAMissingValue(
        bool shortcut,
        RegistryRights rights
    )
    {
        BaseCustomizeSetting setting = shortcut ? Arrow() : Menu();
        using var key = Registry.CurrentUser.CreateSubKey(shortcut ? _root : Inproc);
        var name = shortcut ? "29" : "";
        var value = shortcut ? @"%windir%\System32\shell32.dll,-50" : "";
        key.SetValue(name, value, RegistryValueKind.String);
        await WithDeniedAccessAsync(key, rights, async () =>
        {
            if (rights == RegistryRights.QueryValues)
                await Assert.ThrowsAsync<IOException>(setting.GetStateAsync);

            var call = NewCall();
            Assert.False((await setting.ApplyAsync(shortcut, call)).Ok);
            Assert.False(call.Changes.HasConfirmedMutation);
            Assert.Null(Assert.Single(call.Changes.FailedSteps).Retry);
            Assert.Equal(value, key.GetValue(name));
        });
    }

    private static async Task WithDeniedAccessAsync(
        RegistryKey key,
        RegistryRights rights,
        Func<Task> action
    )
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = key.GetAccessControl();
        var deny = new RegistryAccessRule(
            identity.User!,
            rights,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny
        );
        try
        {
            acl.AddAccessRule(deny);
            key.SetAccessControl(acl);
            await action();
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(deny);
            key.SetAccessControl(acl);
        }
    }

    private static async Task AssertProtectedAsync(BaseCustomizeSetting setting)
    {
        foreach (var enabled in new[] { true, false })
        {
            var call = NewCall();
            Assert.False((await setting.ApplyAsync(enabled, call)).Ok);
            Assert.False(call.Changes.HasConfirmedMutation);
            Assert.Null(Assert.Single(call.Changes.FailedSteps).Retry);
        }
    }

    private sealed class TestMenu : Preferences.ClassicContextMenu
    {
        public int RefreshCount { get; private set; }
        public Action? OnRefresh { get; set; }

        protected override Task ExecutePostActionAsync()
        {
            RefreshCount++;
            OnRefresh?.Invoke();
            return Task.CompletedTask;
        }
    }

    private sealed class TestArrow : Desktop.ShortcutArrow
    {
        public int RefreshCount { get; private set; }
        public Action? OnRefresh { get; set; }

        protected override Task ExecutePostActionAsync()
        {
            RefreshCount++;
            OnRefresh?.Invoke();
            return Task.CompletedTask;
        }
    }
}
