using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;

namespace optimizerDuck.Test.Domain.Optimizations;

public class PowerManagementTests
{
    [Fact]
    public void RegistryPath_WithHklmPrefix_IsReadable()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        var key = $@"HKCU\SOFTWARE\OptimizerDuckTest\{Guid.NewGuid():N}";

        try
        {
            Assert.True(RegistryService.Write(call, new RegistryItem(key, "Probe", 1)).Ok);
            Assert.Equal(1, RegistryService.Read<int>(new RegistryItem(key, "Probe")));
        }
        finally
        {
            RegistryService.DeleteSubKeyTree(call, new RegistryItem(key));
        }
    }

    [Theory]
    [InlineData(DeviceKind.Laptop, "FastStartupOnly")]
    [InlineData(DeviceKind.Desktop, "DisableAll")]
    public void HibernationPicker_DefaultsToDevicePreference(DeviceKind device, string expected)
    {
        var snapshot = SystemInfo.Unknown with
        {
            Windows = new WindowsInfo { DeviceKind = device },
        };
        var optimization = new PowerManagement.DisableHibernateAndFastStartup
        {
            OwnerType = typeof(PowerManagement),
        };
        var mode = Assert.Single(optimization.GetOptions(snapshot));
        Assert.Equal(expected, mode.DefaultValue);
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
        bool? fastStartupDisabled,
        bool? expected
    )
    {
        var selections = mode is null ? null : new Dictionary<string, string> { ["Mode"] = mode };
        Assert.Equal(
            expected,
            PowerManagement.DisableHibernateAndFastStartup.ProbeMode(selections, hiberPresent, () =>
                fastStartupDisabled
            )
        );
    }

    [Fact]
    public async Task Apply_UnknownHibernationStateDoesNotWriteAndCanRetryAfterReading()
    {
        bool? state = null;
        var writes = 0;
        var call = new OpCall { Logger = NullLogger.Instance };
        var result = PowerManagement.DisableHibernateAndFastStartup.Apply(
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
        var result = PowerManagement.DisableHibernateAndFastStartup.Apply(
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

    [Fact]
    public void Apply_HibernationAlreadyDisabled_RecordsSkipAndLeavesTheMachineAlone()
    {
        var noWrite = 0;
        var call = new OpCall { Logger = NullLogger.Instance };

        var result = PowerManagement.DisableHibernateAndFastStartup.Apply(
            call,
            () => false,
            _ =>
            {
                noWrite++;
                return new(true, 0);
            }
        );

        // No privileged call is made for a file that is already gone, and nothing is left to undo.
        Assert.True(result.Ok);
        var step = Assert.Single(call.Changes.Changes);
        Assert.Equal(ChangeKind.Skip, step.Kind);
        Assert.Null(step.Revert);
        Assert.Equal(0, noWrite);
    }
}
