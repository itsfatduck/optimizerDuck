using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.Serialization;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.UI.ViewModels.Dialogs;

namespace optimizerDuck.Test.Services.Optimization;

public partial class OptimizationMetadataAndStateTests
{
    [Fact]
    public async Task Reconfigure_RetainsOwnedGroupsAcrossDriftAndReapplyWithoutClaimingSkips()
    {
        var item = new DisableOptionalFeatureServices { BluetoothReady = false };
        var path = TrackRevertFile(item.Id);
        TrackHistoryFile(item.Id);
        var manager = NewRevertManager();
        var original = new AppliedOptionBatch(
            Guid.NewGuid(),
            Selected("DisablePrinting", "DisableBluetooth", "DisableXbox")
        );
        await AppendServiceAsync(manager, item, "SPOOLER", original);
        await AppendServiceAsync(manager, item, "bthserv", original);
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), item);
        Assert.True(item.State.IsDrifted);

        var apply = item.Picker(reconfigure: false);
        Assert.True(apply.Options.Single(x => x.Key == "DisablePrinting").IsLockedAlreadySet);
        var reapplied = apply.BuildConfirmResult();
        Assert.Equal(OptimizationOptionsAction.Apply, reapplied.Action);
        Assert.Equal("false", reapplied.SelectedOptions!["DisablePrinting"]);
        Assert.Equal("true", reapplied.SelectedOptions["DisableBluetooth"]);
        Assert.Equal("false", reapplied.SelectedOptions["DisableXbox"]);
        await AppendServiceAsync(
            manager,
            item,
            "bthserv",
            new(Guid.NewGuid(), reapplied.SelectedOptions)
        );

        var reopened = new DisableOptionalFeatureServices();
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), reopened);
        Assert.True(reopened.State.IsApplied);
        Assert.Equal("false", reopened.State.LastAppliedOptions!["DisablePrinting"]);
        Assert.Equal(
            "false",
            reopened.State.GetInitialOptions(isReconfiguring: false)!["DisablePrinting"]
        );
        Assert.Equal(
            "true",
            reopened.State.GetInitialOptions(isReconfiguring: true)!["DisablePrinting"]
        );
        var picker = reopened.Picker(reconfigure: true);
        Assert.False(picker.ShowUnknownSelection);
        var printing = picker.Options.Single(x => x.Key == "DisablePrinting");
        var bluetooth = picker.Options.Single(x => x.Key == "DisableBluetooth");
        Assert.True(printing.IsInteractiveToggle);
        Assert.True(printing.BoolValue);
        Assert.True(bluetooth.IsInteractiveToggle);
        Assert.True(bluetooth.BoolValue);
        Assert.True(picker.Options.Single(x => x.Key == "DisableXbox").IsLockedAlreadySet);
        Assert.Equal("true", picker.BuildSelectedOptions()["DisablePrinting"]);
        Assert.Equal("false", picker.BuildSelectedOptions()["DisableXbox"]);
        var details = Details(reopened);
        Assert.True(details.CanReconfigure);
        Assert.True(details.ShowOptionsSection);
        Assert.False(details.ShowUnknownOptions);
        Assert.Equal(
            new[] { printing.Label, bluetooth.Label },
            details.SelectedOptions.Select(x => x.Label)
        );
        Assert.All(details.SelectedOptions, x =>
            Assert.Equal(SelectedOptionState.Enabled, x.State)
        );
        printing.BoolValue = false;
        Assert.Equal(OptimizationOptionsAction.Apply, picker.BuildConfirmResult().Action);
        bluetooth.BoolValue = false;
        Assert.Equal(OptimizationOptionsAction.Revert, picker.BuildConfirmResult().Action);

        // Revert pruned Printing, but the surviving Bluetooth entry still repeats the original request.
        var residual = await RevertManager.GetRevertDataAsync(item.Id);
        Assert.NotNull(residual);
        residual.Steps[0] = null;
        await File.WriteAllTextAsync(
            path,
            JsonSerializer.Serialize(residual, AppJsonContext.Default.RevertData),
            TestContext.Current.CancellationToken
        );
        WriteHistorySelection(item.Id, Selected("DisablePrinting"));
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), reopened);
        var remaining = reopened.Picker(reconfigure: true);
        Assert.False(remaining.ShowUnknownSelection);
        Assert.False(Details(reopened).ShowUnknownOptions);
        Assert.True(remaining.Options.Single(x => x.Key == "DisablePrinting").IsLockedAlreadySet);
        Assert.Equal("false", remaining.BuildSelectedOptions()["DisablePrinting"]);
        Assert.Equal("true", remaining.BuildSelectedOptions()["DisableBluetooth"]);
        Assert.Equal(bluetooth.Label, Assert.Single(Details(reopened).SelectedOptions).Label);

        File.Delete(path);
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), reopened);
        Assert.Null(reopened.State.LastAppliedOptions);
        Assert.Null(reopened.State.ReconfigureOptions);
        Assert.False(Details(reopened).ShowOptionsSection);
    }

    [Fact]
    public async Task Reconfigure_LegacyServiceBackupKeepsUnknownOptionsSeparateFromExternalLocks()
    {
        var item = new DisableOptionalFeatureServices();
        TrackRevertFile(item.Id);
        TrackHistoryFile(item.Id);
        var manager = NewRevertManager();
        await AppendServiceAsync(manager, item, "PrintNotify", null);
        WriteHistorySelection(item.Id, Selected("DisableXbox"));
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), item);

        var details = Details(item);
        Assert.True(item.State.IsUnverified);
        Assert.Null(item.State.LastAppliedOptions);
        Assert.True(details.CanReconfigure);
        Assert.True(details.ShowOptionsSection);
        Assert.True(details.ShowUnknownOptions);
        Assert.Empty(details.SelectedOptions);
        var legacy = item.Picker(reconfigure: true);
        Assert.True(legacy.ShowUnknownSelection);
        var printing = legacy.Options.Single(x => x.Key == "DisablePrinting");
        Assert.True(printing.IsInteractiveToggle);
        Assert.False(printing.BoolValue);
        Assert.True(legacy.Options.Single(x => x.Key == "DisableXbox").IsLockedAlreadySet);
        Assert.True(legacy.WillRevertOnConfirm);

        await AppendServiceAsync(
            manager,
            item,
            "BTAGService",
            new(Guid.NewGuid(), Selected("DisableBluetooth"))
        );
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), item);
        Assert.True(item.State.IsUnverified);
        var mixed = item.Picker(reconfigure: true);
        Assert.True(mixed.ShowUnknownSelection);
        Assert.True(mixed.Options.Single(x => x.Key == "DisablePrinting").IsInteractiveToggle);
        Assert.False(mixed.Options.Single(x => x.Key == "DisablePrinting").BoolValue);
        Assert.True(mixed.Options.Single(x => x.Key == "DisableBluetooth").BoolValue);
        Assert.True(mixed.Options.Single(x => x.Key == "DisableXbox").IsLockedAlreadySet);
        var mixedDetails = Details(item);
        Assert.True(mixedDetails.ShowOptionsSection);
        Assert.True(mixedDetails.ShowUnknownOptions);
        Assert.Equal(
            mixed.Options.Single(x => x.Key == "DisableBluetooth").Label,
            Assert.Single(mixedDetails.SelectedOptions).Label
        );
    }

    [Theory]
    [InlineData("RetiredService", false)]
    [InlineData("RetiredService", true)]
    [InlineData("bthserv", false)]
    public async Task Reconfigure_IncompleteStepsKeepWarningsWithoutUnlockingUnrelatedGroups(
        string service,
        bool hasBatch
    )
    {
        var item = new DisableOptionalFeatureServices();
        var path = TrackRevertFile(item.Id);
        TrackHistoryFile(item.Id);
        var manager = NewRevertManager();
        await AppendServiceAsync(
            manager,
            item,
            service,
            hasBatch ? new(Guid.NewGuid(), Selected("DisablePrinting")) : null
        );
        await AppendServiceAsync(
            manager,
            item,
            "BTAGService",
            new(Guid.NewGuid(), Selected("DisableBluetooth"))
        );
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), item);

        var details = Details(item);
        var picker = item.Picker(reconfigure: true);
        Assert.True(details.ShowUnknownOptions);
        Assert.True(details.ShowOptionsSection);
        Assert.True(picker.ShowUnknownSelection);
        var known = Assert.Single(picker.Options, x => x.IsInteractiveToggle);
        Assert.Equal("DisableBluetooth", known.Key);
        Assert.True(known.BoolValue);
        Assert.Equal(known.Label, Assert.Single(details.SelectedOptions).Label);
        Assert.True(picker.Options.Single(x => x.Key == "DisablePrinting").IsLockedAlreadySet);
        Assert.Equal("false", picker.BuildSelectedOptions()["DisablePrinting"]);

        File.Delete(path);
        await OptimizationService.UpdateOptimizationStateAsync(PopulatedSnapshot(), item);
        Assert.False(Details(item).ShowUnknownOptions);
        Assert.False(Details(item).ShowOptionsSection);
    }

    [Fact]
    public void ServiceOptions_RequireAReadableStepMatchingTheSameBatch()
    {
        var batch = new AppliedOptionBatch(Guid.NewGuid(), Selected("DisablePrinting"));
        var data = new ServiceRevertStep
        {
            ServiceName = "Spooler",
            OriginalStartupType = ServiceStartupType.Manual,
        }.ToData();
        var (owned, unknown, incomplete) =
            BloatwareAndServices.DisableOptionalFeatureServices.GetOwnedOptions([
                null,
                new()
                {
                    Type = "Registry",
                    Data = data,
                    OptionBatch = batch,
                },
                new()
                {
                    Type = "Service",
                    Data = new() { ["ServiceName"] = "Spooler" },
                    OptionBatch = batch,
                },
                new()
                {
                    Type = "Service",
                    Data = new ServiceRevertStep
                    {
                        ServiceName = "BTAGService",
                        OriginalStartupType = ServiceStartupType.Automatic,
                    }.ToData(),
                    OptionBatch = new(Guid.NewGuid(), Selected("DisableXbox")),
                },
            ]);

        Assert.True(incomplete);
        Assert.Empty(owned);
        Assert.Equal("DisableBluetooth", Assert.Single(unknown));
    }

    [Fact]
    public async Task Details_SingleChoiceUsesOnlyTheLatestSurvivingMode()
    {
        var item = new PowerManagement.DisableHibernateAndFastStartup
        {
            OwnerType = typeof(PowerManagement),
        };
        TrackRevertFile(item.Id);
        TrackHistoryFile(item.Id);
        var manager = NewRevertManager();
        var token = TestContext.Current.CancellationToken;
        await manager.AppendRevertStepAsync(
            item.Id,
            item.OptimizationKey,
            new RegistryRevertStep
            {
                Action = RevertAction.NoPreviousValue,
                Path = @"HKCU\Software\TestOptimizerDuckOptions",
                Name = "HiberbootEnabled",
            },
            new(Guid.NewGuid(), new Dictionary<string, string> { ["Mode"] = "FastStartupOnly" }),
            token
        );
        await manager.AppendRevertStepAsync(
            item.Id,
            item.OptimizationKey,
            new HibernationRevertStep { WasPresent = true },
            new(Guid.NewGuid(), new Dictionary<string, string> { ["Mode"] = "DisableAll" }),
            token
        );
        WriteHistorySelection(
            item.Id,
            new Dictionary<string, string> { ["Mode"] = "FastStartupOnly" }
        );
        await OptimizationService.UpdateOptimizationStateAsync(SystemInfo.Unknown, item);

        var selected = item.State.GetInitialOptions(isReconfiguring: true);
        Assert.Equal("DisableAll", selected!["Mode"]);
        var option = Assert.Single(item.GetOptions(SystemInfo.Unknown, selected));
        Assert.Equal("DisableAll", option.DefaultValue);
        var display = Assert.Single(Details(item).SelectedOptions);
        Assert.Equal(SelectedOptionState.Choice, display.State);
        Assert.Equal(Loc.Instance[$"{item.Prefix}.Option.Mode.DisableAll.Label"], display.Value);

        await manager.AppendRevertStepAsync(
            item.Id,
            item.OptimizationKey,
            new HibernationRevertStep { WasPresent = true },
            new(Guid.NewGuid(), new Dictionary<string, string> { ["Mode"] = "RetiredMode" }),
            token
        );
        await OptimizationService.UpdateOptimizationStateAsync(SystemInfo.Unknown, item);
        Assert.True(Details(item).ShowUnknownOptions);
        var previous = item.State.GetInitialOptions(isReconfiguring: true);
        var picker = new OptimizationOptionsViewModel(
            item,
            item.GetOptions(SystemInfo.Unknown, previous),
            requiresAtLeastOneSelection: false,
            isReconfiguring: true,
            previousSelections: previous
        );
        Assert.True(picker.ShowUnknownSelection);
        Assert.Equal("FastStartupOnly", Assert.Single(picker.Options).SelectedChoiceValue);
    }

    private static OptimizationDetailsViewModel Details(IOptimization item) =>
        new(item, SystemInfo.Unknown, new NoopSnackbarService(), NullLogger.Instance);

    private static Task AppendServiceAsync(
        RevertManager manager,
        IOptimization item,
        string service,
        AppliedOptionBatch? batch
    ) =>
        manager.AppendRevertStepAsync(
            item.Id,
            item.OptimizationKey,
            new ServiceRevertStep
            {
                ServiceName = service,
                OriginalStartupType = ServiceStartupType.Manual,
            },
            batch,
            TestContext.Current.CancellationToken
        );

    [Optimization(
        Id = "6FA239E2-8F64-46F6-BB39-9AC533E69957",
        Risk = OptimizationRisk.Safe,
        Tags = OptimizationTags.System
    )]
    private sealed class DisableOptionalFeatureServices
        : BloatwareAndServices.DisableOptionalFeatureServices
    {
        public DisableOptionalFeatureServices() => OwnerType = typeof(BloatwareAndServices);

        public bool BluetoothReady { get; init; } = true;

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult<bool?>(
                appliedOptions is null
                    ? null
                    : BluetoothReady || !appliedOptions.GetBool("DisableBluetooth")
            );

        internal OptimizationOptionsViewModel Picker(bool reconfigure)
        {
            var previous = State.GetInitialOptions(reconfigure);
            return new(
                this,
                BuildOptions(previous, group =>
                    BluetoothReady || !group.Any(service => service.Name == "bthserv")
                ),
                RequiresAtLeastOneSelection,
                reconfigure,
                previous
            );
        }
    }
}
