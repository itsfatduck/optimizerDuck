using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using Hibernation = optimizerDuck.Domain.Optimizations.Categories.PowerManagement.DisableHibernateAndFastStartup;

namespace optimizerDuck.Test.Domain.Optimizations;

public class PowerManagementTests
{
    private const string PolicyPath = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\System";
    private const string LocalPath = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    private static RegistryValueRead DWord(int value) =>
        new(RegistryReadState.Present, RegistryValueKind.DWord, value);

    [Fact]
    public void RegistryPath_WithHkcuPrefix_IsReadable()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        var key = $@"Software\TestOptimizerDuckPower_{Guid.NewGuid():N}";
        var target = new RegistryItem($@"HKCU\{key}", "Probe", 1);

        try
        {
            Assert.True(RegistryService.Write(call, target).Ok);
            Assert.Equal(1, RegistryService.Read<int>(target));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    [Theory]
    [InlineData(DeviceKind.Laptop, "FastStartupOnly")]
    [InlineData(DeviceKind.Desktop, "DisableAll")]
    [InlineData(DeviceKind.Unknown, "FastStartupOnly")]
    public void HibernationPicker_DefaultsToDevicePreference(DeviceKind device, string expected)
    {
        var snapshot = SystemInfo.Unknown with
        {
            Windows = new WindowsInfo { DeviceKind = device },
        };
        var optimization = new Hibernation { OwnerType = typeof(PowerManagement) };
        var mode = Assert.Single(optimization.GetOptions(snapshot));
        Assert.Equal(expected, mode.DefaultValue);
    }

    [Theory]
    [InlineData("DisableAll", "DisableAll")]
    [InlineData("FastStartupOnly", "FastStartupOnly")]
    [InlineData("obsolete", "FastStartupOnly")]
    public void HibernationPicker_OnlyReusesKnownModes(string previous, string expected)
    {
        var optimization = new Hibernation { OwnerType = typeof(PowerManagement) };
        var saved = new Dictionary<string, string> { ["Mode"] = previous };
        var option = Assert.Single(optimization.GetOptions(SystemInfo.Unknown, saved));
        Assert.Equal(expected, option.DefaultValue);
    }

    [Theory]
    [InlineData(null, true, true, false)]
    [InlineData(null, false, false, true)]
    [InlineData(null, null, true, null)]
    [InlineData("FastStartupOnly", true, true, true)]
    [InlineData("DisableAll", false, false, true)]
    [InlineData("DisableAll", true, true, false)]
    [InlineData("FastStartupOnly", true, false, false)]
    [InlineData("FastStartupOnly", false, false, true)]
    [InlineData("FastStartupOnly", null, false, null)]
    [InlineData("", false, true, null)]
    public void ProbeHibernation_RequiresAllModesWhenNoSelectionWasSaved(
        string? mode,
        bool? hiberPresent,
        bool fastStartupDisabled,
        bool? expected
    )
    {
        var selections = mode is null ? null : new Dictionary<string, string> { ["Mode"] = mode };
        Assert.Equal(
            expected,
            Hibernation.ProbeMode(selections, hiberPresent, item =>
                item.Path == PolicyPath ? default : DWord(fastStartupDisabled ? 0 : 1)
            )
        );
    }

    [Fact]
    public void ProbeFastStartup_UsesTheCurrentPolicyEvenAfterSavingTheSelection()
    {
        var saved = new Dictionary<string, string> { ["Mode"] = "FastStartupOnly" };
        RegistryValueRead policy = default;
        var local = DWord(0);

        bool? Probe(bool present = true) => Hibernation.ProbeMode(saved, present, item =>
            {
                Assert.Equal("HiberbootEnabled", item.Name);
                return item.Path switch
                {
                    PolicyPath => policy,
                    LocalPath => local,
                    _ => throw new InvalidOperationException(item.Path),
                };
            });

        Assert.True(Probe());
        policy = DWord(1);
        Assert.False(Probe());
        Assert.True(Probe(false));
        policy = new(RegistryReadState.Error);
        Assert.Null(Probe());
        policy = new(RegistryReadState.Present, RegistryValueKind.String, "0");
        Assert.Null(Probe());
        policy = DWord(2);
        Assert.Null(Probe());
        policy = DWord(0);
        Assert.True(Probe());
        local = default;
        Assert.False(Probe());
        local = new(RegistryReadState.Error);
        Assert.Null(Probe());
    }

    [Theory]
    [InlineData("")]
    [InlineData("disableall")]
    [InlineData("obsolete")]
    public void InvalidMode_DoesNotReadOrChangeWindows(string mode)
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = Hibernation.Apply(
            call,
            mode,
            () => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            (_, _, _) => throw new InvalidOperationException()
        );

        Assert.False(result.Ok);
        Assert.Null(call.Changes.OptionBatch);
        Assert.Null(Assert.Single(call.Changes.FailedSteps).Retry);
        Assert.False(call.Changes.ModifiedSystem);
    }

    [Fact]
    public void FastStartupOnly_ChecksLivePolicyAndPreservesUnrecognizedLocalValuesOnEveryAttempt()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        RegistryValueRead policy = default;
        var local = DWord(1);
        bool? present = true;
        Func<string?>? guard = null;
        var result = Hibernation.Apply(
            call,
            "FastStartupOnly",
            () => present,
            _ => throw new InvalidOperationException(),
            item => item.Path == PolicyPath ? policy : local,
            (_, target, check) =>
            {
                Assert.Equal(new RegistryItem(LocalPath, "HiberbootEnabled", 0), target);
                guard = check;
                return OpResult.Success();
            }
        );

        Assert.True(result.Ok);
        Assert.Equal("FastStartupOnly", call.Changes.OptionBatch?.Options["Mode"]);
        Assert.NotNull(guard);
        Assert.Null(guard());
        policy = DWord(1);
        Assert.NotNull(guard());
        policy = new(RegistryReadState.Error);
        Assert.NotNull(guard());
        policy = DWord(0);
        local = new(RegistryReadState.Present, RegistryValueKind.String, "1");
        Assert.NotNull(guard());
        local = DWord(2);
        Assert.NotNull(guard());
        local = new(RegistryReadState.Error);
        Assert.NotNull(guard());
        local = default;
        Assert.Null(guard());
        present = false;
        Assert.NotNull(guard());
        present = null;
        Assert.NotNull(guard());
    }

    [Fact]
    public async Task DisableAll_RetryDoesNotRemoveTheFileWhenPolicyRequiresIt()
    {
        var policy = new RegistryValueRead(RegistryReadState.Error);
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = Hibernation.Apply(
            call,
            "DisableAll",
            () => true,
            _ => throw new InvalidOperationException(),
            item =>
            {
                Assert.Equal(new RegistryItem(PolicyPath, "HiberbootEnabled"), item);
                return policy;
            },
            (_, _, _) => throw new InvalidOperationException()
        );

        Assert.False(result.Ok);
        Assert.False(call.Changes.ModifiedSystem);
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.NotNull(failure.Retry);
        policy = DWord(1);
        var retry = new OpCall { Logger = NullLogger.Instance };
        var blocked = await failure.Retry(retry);
        Assert.False(blocked.Ok);
        Assert.NotEqual(result.Error, blocked.Error);
        Assert.False(retry.Changes.ModifiedSystem);
    }

    private static OpResult DisableAll(
        OpCall call,
        Func<bool?> read,
        Func<bool, HibernationService.HibernationChangeResult> write
    ) =>
        Hibernation.Apply(
            call,
            "DisableAll",
            read,
            write,
            _ => default,
            (_, _, _) => throw new InvalidOperationException()
        );

    [Fact]
    public async Task Apply_UnknownHibernationStateDoesNotWriteAndCanRetryAfterReading()
    {
        bool? state = null;
        var writes = 0;
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = DisableAll(
            call,
            () => state,
            present =>
            {
                writes++;
                state = present;
                return new(true, 0);
            }
        );

        Assert.False(result.Ok);
        Assert.Equal(0, writes);
        Assert.False(call.Changes.DidApplyAnything);
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.NotNull(failure.Retry);

        state = true;
        var retry = new OpCall { Logger = NullLogger.Instance };
        Assert.True((await failure.Retry(retry)).Ok);
        Assert.False(state);
        Assert.Equal(1, writes);
        var undo = Assert.IsType<HibernationRevertStep>(
            Assert.Single(retry.Changes.Changes).Revert
        );
        Assert.True(undo.WasPresent);
    }

    [Theory]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, null, false, true, false)]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, null, false, true, false)]
    public void Apply_RecordsVerifiedOutcomeAndPreservesUndoWhenTheFileMayHaveChanged(
        bool nativeSuccess,
        bool? readback,
        bool succeeds,
        bool keepsBackup,
        bool confirmsMutation
    )
    {
        bool? state = true;
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = DisableAll(
            call,
            () => state,
            present =>
            {
                Assert.False(present);
                state = readback;
                return new(nativeSuccess, nativeSuccess ? 0u : 0xC0000061u);
            }
        );

        Assert.Equal(succeeds, result.Ok);
        Assert.Equal(confirmsMutation, call.Changes.HasConfirmedMutation);
        var step = Assert.Single(call.Changes.Changes);
        if (keepsBackup)
            Assert.True(Assert.IsType<HibernationRevertStep>(step.Revert).WasPresent);
        else
            Assert.Null(step.Revert);
    }

    [Fact]
    public void Apply_NoUsbDeviceChanged_RecordsSkipWithoutCompensation()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = PowerManagement.DisableUSBPowerSaving.Apply(call, _ =>
            [new UsbPowerService.HubWrite(@"USB\ROOT_HUB30\1", null, false)]
        );

        Assert.True(result.Ok);
        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.Skip, step.Kind);
        Assert.Null(step.Revert);
        Assert.Null(result.Revert);
    }

    [Fact]
    public void Apply_DisconnectedUsbDeviceRetainsUndoWithoutConfirmingAMutation()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = PowerManagement.DisableUSBPowerSaving.Apply(call, _ =>
            [new UsbPowerService.HubWrite("disconnected", true, true)]
        );

        Assert.False(result.Ok);
        Assert.True(call.Changes.DidApplyAnything);
        Assert.False(call.Changes.HasConfirmedMutation);
    }

    [Theory]
    [InlineData("DisableAll")]
    [InlineData("FastStartupOnly")]
    public void Apply_HibernationAlreadyDisabled_RecordsSkipAndLeavesTheMachineAlone(string mode)
    {
        var call = new OpCall { Logger = NullLogger.Instance };

        var result = Hibernation.Apply(
            call,
            mode,
            () => false,
            _ => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),
            (_, _, _) => throw new InvalidOperationException()
        );

        Assert.True(result.Ok);
        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.Skip, step.Kind);
        Assert.Null(step.Revert);
    }

    [Theory]
    [InlineData(19041, DeviceKind.Laptop, true, ConditionState.Available)]
    [InlineData(22631, DeviceKind.Laptop, false, ConditionState.Unsupported)]
    [InlineData(22631, DeviceKind.Laptop, null, ConditionState.Error)]
    [InlineData(22631, DeviceKind.Unknown, true, ConditionState.Error)]
    [InlineData(22631, DeviceKind.Desktop, true, ConditionState.Unsupported)]
    [InlineData(18363, DeviceKind.Laptop, true, ConditionState.Unsupported)]
    public void ModernStandby_OnlyBlocksKnownIncompatibleMachines(
        int build,
        DeviceKind device,
        bool? supportsS0,
        ConditionState expected
    )
    {
        var snapshot = SystemInfo.Unknown with
        {
            Windows = new WindowsInfo { DeviceKind = device, BuildNumber = build },
        };
        var result = ModernStandbyCondition.Evaluate(snapshot, () => supportsS0);
        Assert.Equal(expected, result.State);
        Assert.Equal(expected == ConditionState.Unsupported, result.IsBlocking);
    }

    [Fact]
    public void ModernStandby_BothPowerSourcesUseTheCapabilityCondition()
    {
        var optimization = new PowerManagement.DisableModernStandbyNetworking();
        Assert.Equal(typeof(ModernStandbyCondition), optimization.ConditionType);
        const string path =
            @"HKLM\SOFTWARE\Policies\Microsoft\Power\PowerSettings\f15576e8-98b7-4186-b944-eafa664402d9";
        RegistryItem[] expected = [new(path, "ACSettingIndex", 0), new(path, "DCSettingIndex", 0)];
        Assert.Equal(expected, new StandbyTargets().Items);
    }

    private sealed class StandbyTargets : PowerManagement.DisableModernStandbyNetworking
    {
        public RegistryItem[] Items => RegistryItems;
    }

    [Fact]
    public void UsbPowerSaving_AccountsForThePowerTradeOff() =>
        Assert.Equal(OptimizationRisk.Moderate, new PowerManagement.DisableUSBPowerSaving().Risk);
}
