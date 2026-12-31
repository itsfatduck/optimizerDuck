using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Exceptions;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Dialogs;

namespace optimizerDuck.Test.Services.OptimizationServices;

public class UsbPowerServiceTests
{
    [Fact]
    public void WriteQuery_ReturnsLocatableInstances()
    {
        var paths = WmiHelper.Query(
            UsbPowerService.DeviceQuery,
            items => items.Select(device => device["__PATH"] as string).ToList(),
            @"root\wmi"
        );

        if (paths is not { Count: > 0 })
        {
            var count = WmiHelper.Query(
                "SELECT InstanceName FROM MSPower_DeviceEnable",
                items => (int?)items.Count,
                @"root\wmi"
            );
            if (count is null)
                Assert.Skip("This host cannot query MSPower_DeviceEnable in root\\wmi.");
            if (count == 0)
                Assert.Skip("This host exposes no root\\wmi power rows.");
        }

        Assert.NotNull(paths);
        Assert.NotEmpty(paths);
        Assert.All(paths, path => Assert.False(string.IsNullOrEmpty(path)));
    }

    [Fact]
    public void SelectRootHubs_MixedDevices_OnlyTargetsUsbRootHubs()
    {
        var root = new Hub(@"USB\ROOT_HUB30\1_0", true);
        var legacy = new Hub(@"usb\root_hub20\2_0", true);
        var peripheral = new Hub(@"USB\VID_0001&PID_0002\3_0", true);
        var unrelated = new Hub(@"PCI\USB\ROOT_HUB30\4_0", true);

        var hubs = UsbPowerService.SelectRootHubs([peripheral, root, unrelated, legacy]);
        Assert.Collection(hubs, hub => Assert.Same(root, hub), hub => Assert.Same(legacy, hub));
        UsbPowerService.Disable(hubs, null);

        Assert.Equal(1, root.Writes);
        Assert.Equal(1, legacy.Writes);
        Assert.Equal(0, peripheral.Writes);
        Assert.Equal(0, unrelated.Writes);
    }

    [Fact]
    public void Disable_CapturesOnlyTheHubsItChangesDuringThisPass()
    {
        var disconnected = new Hub("gone", true);
        var alreadyDisabled = new Hub("off", false);
        var before = UsbPowerService.Capture([disconnected, alreadyDisabled]);
        Assert.NotNull(before);

        var newlyConnected = new Hub("new", true);
        var call = NewCall();
        var result = PowerManagement.DisableUSBPowerSaving.Apply(call, name =>
            UsbPowerService.Disable([newlyConnected, alreadyDisabled], name)
        );

        Assert.True(result.Ok);
        var change = Assert.Single(call.Changes.Changes);
        var state = Assert.Single(Assert.IsType<UsbPowerRevertStep>(change.Revert).States);
        Assert.Equal(newlyConnected.InstanceName, state.InstanceName);
        Assert.True(state.Enable);
        Assert.False(newlyConnected.Enabled);
        Assert.Equal(0, disconnected.Writes);
        Assert.Equal(0, alreadyDisabled.Writes);
    }

    [Fact]
    public void Apply_DistinguishesEmptyQueryFromFailureAndUnreadableState()
    {
        var empty = NewCall();
        Assert.True(PowerManagement.DisableUSBPowerSaving.Apply(empty, _ => []).Ok);
        Assert.Equal(ChangeKind.NotApplicable, Assert.Single(empty.Changes.Changes).Kind);

        var unavailable = NewCall();
        Assert.False(PowerManagement.DisableUSBPowerSaving.Apply(unavailable, _ => null).Ok);
        var failure = Assert.Single(unavailable.Changes.FailedSteps);
        Assert.Null(failure.Retry);
        Assert.Null(failure.Revert);

        var unreadable = new Hub("unreadable", null);
        Assert.Null(UsbPowerService.Capture([unreadable]));
        var unknown = NewCall();
        Assert.False(
            PowerManagement
                .DisableUSBPowerSaving.Apply(unknown, name =>
                    UsbPowerService.Disable([unreadable], name)
                )
                .Ok
        );
        var unknownDevice = Assert.Single(unknown.Changes.FailedSteps);
        Assert.NotNull(unknownDevice.Retry);
        Assert.Null(unknownDevice.Revert);
        Assert.Equal(0, unreadable.Writes);
    }

    [Fact]
    public async Task PartialApply_RetryPersistsOnlyTheOriginalHubWhenItReconnects()
    {
        var first = new Hub("first", true);
        var denied = new Hub("second", true) { RefuseWrite = true };
        var unrelated = new Hub("unrelated", true);
        UsbPowerService.IHub[] connected = [first, denied];
        var call = NewCall();
        Assert.False(
            PowerManagement
                .DisableUSBPowerSaving.Apply(call, name => UsbPowerService.Disable(connected, name))
                .Ok
        );
        var failure = Assert.Single(call.Changes.FailedSteps);
        Assert.Null(failure.Revert);
        Assert.NotNull(failure.Retry);
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        )
        {
            StepReaders = new Dictionary<string, Func<JsonObject, IRevertStep>>
            {
                ["UsbPower"] = data => new SimulatedRestore(UsbPowerRevertStep.FromData(data), () =>
                    connected
                ),
            },
        };
        var id = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        try
        {
            await manager.SaveRevertDataAsync(call.Changes, id, "USB", token);
            var data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            var firstBackup = Assert.Single(data.Steps);
            Assert.NotNull(firstBackup);
            var firstState = Assert.Single(UsbPowerRevertStep.FromData(firstBackup.Data).States);
            Assert.Equal(first.InstanceName, firstState.InstanceName);
            Assert.True(firstState.Enable);

            connected = [unrelated];
            var missing = NewCall();
            Assert.False((await failure.Retry(missing)).Ok);
            Assert.Null(Assert.Single(missing.Changes.FailedSteps).Revert);

            var reconnected = new Hub(denied.InstanceName.ToUpperInvariant(), true);
            connected = [unrelated, reconnected];
            var retry = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [failure],
                reverseOrder: false,
                NullLogger.Instance,
                revertManager: manager,
                optimizationId: id,
                optimizationKey: "USB"
            );
            Assert.Empty(retry.FailedSteps);
            Assert.Single(retry.RecoveredSteps);
            Assert.False(reconnected.Enabled);
            Assert.Equal(0, unrelated.Writes);

            data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            var saved = data
                .Steps.Select(step => Assert.Single(UsbPowerRevertStep.FromData(step!.Data).States))
                .ToList();
            Assert.Equal(
                [first.InstanceName, reconnected.InstanceName],
                saved.Select(s => s.InstanceName)
            );
            Assert.All(saved, s => Assert.True(s.Enable));

            // Only the second hub is connected. Its successful revert is removed from disk.
            var optimization = new MockOptimization(id);
            var partial = await manager.RevertAsync(optimization, cancellationToken: token);
            Assert.False(partial.Success);
            Assert.True(reconnected.Enabled);
            data = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(data);
            var remaining = Assert.Single(data.Steps, step => step is not null);
            var pending = Assert.Single(UsbPowerRevertStep.FromData(remaining!.Data).States);
            Assert.Equal(first.InstanceName, pending.InstanceName);

            connected = [first, unrelated];
            var restored = await manager.RevertAsync(optimization, cancellationToken: token);
            Assert.True(restored.Success);
            Assert.True(first.Enabled);
            Assert.Null(await RevertManager.GetRevertDataAsync(id));
            Assert.Equal(0, unrelated.Writes);
        }
        finally
        {
            manager.RemoveRevertData(id);
        }
    }

    [Fact]
    public void Restore_HistoryCountsOnlyHubsThatChanged()
    {
        var changed = new Hub("one", true);
        var unchanged = new Hub("two", true);
        var step = new UsbPowerRevertStep
        {
            States =
            [
                new() { InstanceName = "one", Enable = false },
                new() { InstanceName = "two", Enable = true },
            ],
        };
        var context = TestShell.Context();
        var restored = step.Execute(
            NullLogger.Instance,
            states => UsbPowerService.Restore([changed, unchanged], states),
            context
        );

        var result = new RevertResult();
        result.RecordAttempt(context.Changes, 1, restored);
        Assert.False(changed.Enabled);
        Assert.Equal(0, unchanged.Writes);
        var record = Assert.Single(result.RestoredSteps);
        Assert.Equal(
            1,
            Assert.IsType<UsbPowerDetail>(ChangeDetailCodec.Decode(record)).DeviceCount
        );
        var row = new ChangeRecordStepViewModel(record, ChangeRecordOperation.Revert);
        Assert.Equal(Loc.Instance["Revert.UsbPower.Description"], row.OperationLabel);
    }

    [Fact]
    public void Restore_LegacySnapshotKeepsMissingHubsPendingUntilTheirStateIsVerified()
    {
        var present = new Hub("first", true);
        var missing = new Hub("SECOND", false);
        var unrelated = new Hub("third", true);
        var step = new UsbPowerRevertStep
        {
            States =
            [
                new() { InstanceName = present.InstanceName, Enable = false },
                new() { InstanceName = "second", Enable = true },
            ],
        };
        var legacy = UsbPowerRevertStep.FromData(step.ToData());
        Assert.Throws<StepExecutionException>(() => legacy.Execute(NullLogger.Instance, _ => null));
        var context = TestShell.Context();
        var failure = Assert.Throws<StepExecutionException>(() =>
            legacy.Execute(
                NullLogger.Instance,
                states => UsbPowerService.Restore([present, unrelated], states),
                context
            )
        );
        Assert.Contains("second", failure.ErrorDetail);
        Assert.False(present.Enabled);
        var history = new RevertResult();
        history.RecordAttempt(context.Changes, 1, verified: false);
        var record = Assert.Single(history.RestoredSteps);
        Assert.Equal(
            1,
            Assert.IsType<UsbPowerDetail>(ChangeDetailCodec.Decode(record)).DeviceCount
        );

        missing.IgnoreWrite = true;
        UsbPowerService.IHub[] connected = [present, missing, unrelated];
        Assert.Throws<StepExecutionException>(() =>
            legacy.Execute(NullLogger.Instance, states =>
                UsbPowerService.Restore(connected, states)
            )
        );

        missing.IgnoreWrite = false;
        Assert.True(
            legacy.Execute(NullLogger.Instance, states =>
                UsbPowerService.Restore(connected, states)
            )
        );
        Assert.True(missing.Enabled);
        Assert.Equal(1, present.Writes);
        Assert.Equal(0, unrelated.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_KeepsTheOriginalWhenACompletedWriteCannotBeVerified(
        bool disconnectDuringWrite
    )
    {
        var unverifiable = new Hub("changed", true)
        {
            LoseReadback = true,
            DisconnectDuringWrite = disconnectDuringWrite,
        };
        var unchanged = new Hub("ignored", true) { IgnoreWrite = true };
        var call = NewCall();

        Assert.False(
            PowerManagement
                .DisableUSBPowerSaving.Apply(call, name =>
                    UsbPowerService.Disable([unverifiable, unchanged], name)
                )
                .Ok
        );

        Assert.Collection(
            call.Changes.FailedSteps,
            changed =>
            {
                var step = Assert.IsType<UsbPowerRevertStep>(changed.Revert);
                var state = Assert.Single(step.States);
                Assert.Equal(unverifiable.InstanceName, state.InstanceName);
                Assert.True(state.Enable);
                Assert.False(unverifiable.Enabled);
                var reconnected = new Hub(unverifiable.InstanceName, unverifiable.Enabled);
                Assert.True(
                    step.Execute(NullLogger.Instance, states =>
                        UsbPowerService.Restore([reconnected], states)
                    )
                );
                Assert.True(reconnected.Enabled);
            },
            ignored => Assert.Null(ignored.Revert)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_WithAnUnverifiedWrite_PersistsItsCompensationOnce(bool throwsAfterWrite)
    {
        var hub = new Hub("second", true) { LoseReadback = true };
        var failure = new Change
        {
            Index = 1,
            Name = "USB",
            Ok = false,
            Retry = call =>
            {
                var result = PowerManagement.DisableUSBPowerSaving.Apply(
                    call,
                    name => UsbPowerService.Disable([hub], name),
                    hub.InstanceName
                );
                if (throwsAfterWrite && !result.Ok)
                    throw new InvalidOperationException(
                        "Verification failed after recording the write."
                    );
                return Task.FromResult(result);
            },
        };
        var manager = new RevertManager(
            NullLogger<RevertManager>.Instance,
            TestShell.New(),
            new PowerPlanService(NullLogger<PowerPlanService>.Instance),
            TimeProvider.System
        );
        var id = Guid.NewGuid();
        try
        {
            var unverified = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [failure],
                false,
                NullLogger.Instance,
                manager,
                id,
                "USB"
            );
            Assert.Empty(unverified.RecoveredSteps);
            var pending = Assert.Single(unverified.FailedSteps);
            Assert.NotNull(pending.Revert);
            var backup = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(backup);
            var entry = Assert.Single(backup.Steps);
            Assert.NotNull(entry);
            var original = Assert.Single(UsbPowerRevertStep.FromData(entry.Data).States);
            Assert.Equal(hub.InstanceName, original.InstanceName);
            Assert.True(original.Enable);

            hub.LoseReadback = false;
            var verified = await OptimizationService.RetryFailedStepsWithResultsAsync(
                [pending],
                false,
                NullLogger.Instance,
                manager,
                id,
                "USB"
            );
            Assert.Empty(verified.FailedSteps);
            Assert.Equal(ChangeKind.Skip, Assert.Single(verified.RecoveredSteps).Kind);
            Assert.Equal(1, hub.Writes);
            backup = await RevertManager.GetRevertDataAsync(id);
            Assert.NotNull(backup);
            Assert.Single(backup.Steps);
        }
        finally
        {
            manager.RemoveRevertData(id);
        }
    }

    private static OpCall NewCall() => new() { Logger = NullLogger.Instance };

    private sealed class SimulatedRestore(
        UsbPowerRevertStep step,
        Func<UsbPowerService.IHub[]> connected
    ) : IRevertStep
    {
        public string Type => step.Type;
        public string Description => step.Description;

        public JsonObject ToData() => step.ToData();

        public Task<bool> ExecuteAsync(RevertContext context, ILogger logger) =>
            Task.FromResult(
                step.Execute(logger, states => UsbPowerService.Restore(connected(), states))
            );
    }

    private sealed class Hub(string name, bool? enabled) : UsbPowerService.IHub
    {
        public string InstanceName { get; } = name;
        public bool? Enabled { get; private set; } = enabled;
        public bool RefuseWrite { get; init; }
        public bool DisconnectDuringWrite { get; init; }
        public bool IgnoreWrite { get; set; }
        public bool LoseReadback { get; set; }
        public int Writes { get; private set; }

        public bool? ReadEnabled() => LoseReadback && Writes > 0 ? null : Enabled;

        public void WriteEnabled(bool value)
        {
            Writes++;
            if (RefuseWrite)
                throw new UnauthorizedAccessException();
            if (!IgnoreWrite)
                Enabled = value;
            if (DisconnectDuringWrite)
                throw new InvalidOperationException(
                    "Hub disconnected while committing this write."
                );
        }
    }
}
