using System;
using System.Linq;
using System.Security.AccessControl;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Domain.Revert.Steps;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.TestDoubles;
using Xunit;

namespace optimizerDuck.Test.Services.OptimizationServices;

public sealed class RegistryGuardTests : IDisposable
{
    private readonly string _path = $@"Software\TestOptimizerDuckFlags_{Guid.NewGuid():N}";
    private RegistryItem Flags => new($@"HKCU\{_path}", "Flags");

    private sealed class KeyboardSetting(RegistryItem item)
        : Performance.DisableAccessibilityKeyboardHotkeys
    {
        protected override RegistryItem[] RegistryItems { get; } = [item];
    }

    private static OpCall NewCall() => new() { Logger = NullLogger.Instance };

    [Theory]
    [InlineData("31", "27")]
    [InlineData("7", "3")]
    [InlineData("39", "35")]
    [InlineData("2147483653", "2147483649")]
    public async Task Hotkey_PreservesOtherBitsAndRestoresOriginalText(string before, string after)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("Flags", before);
        var setting = new KeyboardSetting(Flags);
        using var stream = new StreamService(NullLogger<StreamService>.Instance);
        var context = new OptimizationContext
        {
            Logger = NullLogger.Instance,
            Snapshot = SystemInfo.Unknown,
            StreamService = stream,
            Shell = TestShell.New(),
            PowerPlans = new PowerPlanService(NullLogger<PowerPlanService>.Instance),
        };
        Assert.False(
            await setting.IsSystemAtTargetAsync(
                context.Snapshot,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        await setting.ApplyAsync(new Progress<ProcessingProgress>(), context);

        Assert.Equal(after, key.GetValue("Flags"));
        Assert.True(
            await setting.IsSystemAtTargetAsync(
                context.Snapshot,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
        await setting.ApplyAsync(new Progress<ProcessingProgress>(), context);
        Assert.Equal(ChangeKind.Skip, context.Changes.Changes[1].Kind);
        var undo = Assert.IsType<RegistryRevertStep>(context.Changes.Changes[0].Revert);
        Assert.True(await undo.ExecuteAsync(TestShell.Context(), NullLogger.Instance));
        Assert.Equal(before, key.GetValue("Flags"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData(7)]
    public async Task UnreadableFlags_AreNotReplacedAndRetryReadsTheLatestValue(object? original)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        if (original is not null)
            key.SetValue("Flags", original);
        var call = NewCall();
        Assert.Null(
            await new KeyboardSetting(Flags).IsSystemAtTargetAsync(
                SystemInfo.Unknown,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.False(RegistryService.WriteStringFlag(call, Flags, 4, enabled: false).Ok);
        Assert.Equal(original, key.GetValue("Flags"));
        Assert.False(call.Changes.HasConfirmedMutation);

        key.SetValue("Flags", "47");
        var retry = Assert.Single(call.Changes.FailedSteps).Retry;
        Assert.NotNull(retry);
        Assert.True((await retry(NewCall())).Ok);
        Assert.Equal("43", key.GetValue("Flags"));
    }

    [Fact]
    public void Flags_AlreadyAtTarget_DoNotRewriteTheString()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("Flags", "00027");
        var call = NewCall();

        Assert.True(RegistryService.WriteStringFlag(call, Flags, 4, false).Ok);
        Assert.Equal(ChangeKind.Skip, Assert.Single(call.Changes.Changes).Kind);
        Assert.Equal("00027", key.GetValue("Flags"));
    }

    [Theory]
    [InlineData("27", true)]
    [InlineData("00027", true)]
    [InlineData("31", false)]
    [InlineData("invalid", false)]
    public void MaskedWrite_WithoutWriteAccess_SkipsOnlyAnExactMatch(string before, bool matches)
    {
        using var registry = new TestRegistryKey();
        using var key = Registry.CurrentUser.CreateSubKey(registry.NativePath);
        key.SetValue("Flags", before);
        registry.Deny(RegistryRights.SetValue);
        var call = NewCall();

        var result = RegistryService.WriteStringFlag(
            call,
            new RegistryItem(registry.Path, "Flags"),
            4,
            false
        );

        Assert.Equal(matches, result.Ok);
        if (matches)
            Assert.Equal(ChangeKind.Skip, Assert.Single(call.Changes.Changes).Kind);
        else
            Assert.Single(call.Changes.FailedSteps);
        Assert.False(call.Changes.HasConfirmedMutation);
        Assert.Equal(before, key.GetValue("Flags"));
    }

    [Fact]
    public void ReadOnlyOverride_SkipsMatchingValuesAndPreservesOthers()
    {
        using var registry = new TestRegistryKey();
        using var key = Registry.CurrentUser.CreateSubKey(registry.NativePath);
        key.SetValue("", "mine");
        registry.Deny(RegistryRights.SetValue);
        var call = NewCall();
        Assert.True(
            RegistryService.WriteIfMissing(call, new RegistryItem(registry.Path, null, "mine")).Ok
        );
        Assert.Equal(ChangeKind.Skip, Assert.Single(call.Changes.Changes).Kind);
        Assert.False(
            RegistryService
                .WriteIfMissing(NewCall(), new RegistryItem(registry.Path, null, "other"))
                .Ok
        );
        Assert.Equal("mine", key.GetValue(""));
    }

    [Fact]
    public void LongKeys_AreNotReportedAsMissingOrCleanedUp()
    {
        string part = new('x', 200);
        foreach (
            string subkey in new[]
            {
                new string('x', 256),
                string.Join('\\', Enumerable.Repeat(part, 166)),
            }
        )
        {
            var item = new RegistryItem(Flags.Path + "\\" + subkey, "Flags");
            Assert.False(RegistryService.TryKeyExists(item, out _));
            Assert.False(RegistryService.TryReadValue(item, out _));
            Assert.False(RegistryService.CleanupEmptyKeys([item.Path]).Succeeded);
        }
    }

    [Fact]
    public void InvalidPath_IsNotReportedAsMissing()
    {
        var invalid = new RegistryItem(Flags.Path + "\0truncated", "Flags");
        Assert.False(RegistryService.TryKeyExists(invalid, out _));
        Assert.False(RegistryService.TryReadValue(invalid, out _));
        Assert.False(RegistryService.DeleteValue(NewCall(), invalid).Ok);
    }

    [Fact]
    public void NumLock_PreservesTheHighBitAndSupportsAMissingPreference()
    {
        Assert.True(RegistryService.WriteStringFlag(NewCall(), Flags, 2, true, missing: 0).Ok);
        using var key = Registry.CurrentUser.OpenSubKey(_path, true);
        Assert.NotNull(key);
        Assert.Equal("2", key.GetValue("Flags"));

        key.SetValue("Flags", "2147483651");
        Assert.True(RegistryService.WriteStringFlag(NewCall(), Flags, 2, false, missing: 0).Ok);
        Assert.Equal("2147483649", key.GetValue("Flags"));
    }

    [Fact]
    public void ForeignOverride_CannotBeReplacedOrDeleted()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_path);
        key.SetValue("", "foreign");
        var expected = new RegistryItem(Flags.Path, null, "");

        Assert.False(RegistryService.WriteIfMissing(NewCall(), expected).Ok);
        Assert.False(RegistryService.DeleteValueIfMatches(NewCall(), expected).Ok);
        Assert.Equal("foreign", key.GetValue(""));
    }

    [Fact]
    public async Task GuardedRetry_RechecksPolicyBeforeCreatingAnyKeys()
    {
        var call = NewCall();
        var target = new RegistryItem(Flags.Path, "Value", 1);
        string? reason = "Managed";
        Assert.False(RegistryService.WriteIf(call, target, () => reason).Ok);
        var retry = Assert.Single(call.Changes.FailedSteps).Retry;
        Assert.NotNull(retry);
        Assert.False((await retry(NewCall())).Ok);
        Assert.False(RegistryService.KeyExists(target));

        reason = null;
        Assert.True((await retry(NewCall())).Ok);
        Assert.True(StateProbe.RegistryMatches(target));
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_path, false);
}
