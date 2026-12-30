using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Customize.Categories;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Models.Services;
using optimizerDuck.Resources.Languages;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.Revert;
using optimizerDuck.Services.System;
using optimizerDuck.Services.System.Primitives;
using optimizerDuck.Test.Services.OptimizationServices;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Customize;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.ViewModels;

public class CustomizeItemViewModelTests : IDisposable
{
    private readonly TestRegistryKey _registry = new();
    private string TestKeyPath => _registry.Path;
    private const string RegName = "DropdownVmTest";

    public void Dispose() => _registry.Dispose();

    [CustomizeSetting(Icon = SymbolRegular.Settings24)]
    private sealed class TestDropdownVmSetting(string path) : BaseCustomizeSetting
    {
        public int ApplyCount;

        public override CustomizeControlType ControlType => CustomizeControlType.Dropdown;

        protected override IReadOnlyList<SettingOption>? GetOptions() =>
            [Option("OptionA", path, RegName, 1), Option("OptionB", path, RegName, 2)];

        public override async Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            ApplyCount++;
            return await base.ApplyAsync(value, call);
        }
    }

    private sealed class FakeRegistryWatcher : IRegistryWatcher
    {
        public event EventHandler<string>? RegistryKeyChanged;

        public List<string> WatchedPaths { get; } = [];
        public List<string> UnwatchedPaths { get; } = [];

        public void Watch(string registryPath) => WatchedPaths.Add(registryPath);

        public void Unwatch(string registryPath) => UnwatchedPaths.Add(registryPath);

        public void Raise(string path) => RegistryKeyChanged?.Invoke(this, path);

        public void Dispose() { }
    }

    private (
        TestDropdownVmSetting setting,
        FakeRegistryWatcher watcher,
        CustomizeItemViewModel vm
    ) CreateVm()
    {
        var setting = new TestDropdownVmSetting(TestKeyPath)
        {
            OwnerType = typeof(TestDropdownVmSetting),
        };
        var watcher = new FakeRegistryWatcher();
        var vm = new CustomizeItemViewModel(
            setting,
            NullLoggerFactory.Instance,
            watcher,
            TestRunner.New()
        );
        return (setting, watcher, vm);
    }

    private void WriteValue(int value)
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        RegistryService.Write(call, new RegistryItem(TestKeyPath, RegName, value));
    }

    private void DeleteValue()
    {
        var call = new OpCall { Logger = NullLogger.Instance };
        RegistryService.DeleteValue(call, new RegistryItem(TestKeyPath, RegName));
    }

    private object? ReadValue() =>
        RegistryService.Read<object>(new RegistryItem(TestKeyPath, RegName));

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var token = TestContext.Current.CancellationToken;
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition not met within timeout");
            await Task.Delay(25, token);
        }
    }

    #region Load state

    [Fact]
    public async Task LoadState_OutOfScopeValue_ShowsCustomOptionWithRawValue()
    {
        WriteValue(99);

        var (setting, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();

        Assert.Equal(99, vm.CurrentValue);
        Assert.NotNull(vm.Options);
        Assert.Equal(3, vm.Options!.Count);
        Assert.Equal(99, vm.Options[2].Value);
        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionTranslationKey],
            vm.Options[2].DisplayName
        );
        Assert.Contains(TestKeyPath, watcher.WatchedPaths);
    }

    [Fact]
    public Task ChangeCulture_CustomSelection_RelabelsUntilRegistryRefresh() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            WriteValue(99);
            var original = Loc.CurrentCulture;
            var (setting, watcher, vm) = CreateVm();
            using var cleanup = vm;
            using var subscriptions = watcher;
            try
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("en-US"));
                await vm.LoadStateAsync();
                WriteValue(1);
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("vi-VN"));

                Assert.Equal(99, vm.CurrentValue);
                Assert.NotNull(vm.Options);
                var option = Assert.Single(vm.Options, o => Equals(o.Value, vm.CurrentValue));
                Assert.Equal(
                    Loc.Instance[BaseCustomizeSetting.CustomOptionTranslationKey],
                    option.DisplayName
                );
                Assert.Equal(1, ReadValue());
                await vm.RefreshFromRegistryAsync();
                Assert.Equal(1, vm.CurrentValue);
                Assert.NotNull(vm.Options);
                Assert.DoesNotContain(vm.Options, o => Equals(o.Value, 99));
                Assert.Equal(0, setting.ApplyCount);
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
            }
        });

    [Fact]
    public async Task LoadState_MissingValue_ShowsNotSetOptionWithSentinel()
    {
        DeleteValue();

        var (_, _, vm) = CreateVm();
        await vm.LoadStateAsync();

        Assert.Same(BaseCustomizeSetting.MissingValueSentinel, vm.CurrentValue);
        Assert.Equal(3, vm.Options!.Count);
        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionNotSetTranslationKey],
            vm.Options[2].DisplayName
        );
        Assert.Same(BaseCustomizeSetting.MissingValueSentinel, vm.Options[2].Value);
    }

    [Fact]
    public async Task LoadState_InScopeValue_NoCustomOption()
    {
        WriteValue(2);

        var (_, _, vm) = CreateVm();
        await vm.LoadStateAsync();

        Assert.Equal(2, vm.CurrentValue);
        Assert.Equal(2, vm.Options!.Count);
        Assert.DoesNotContain(vm.Options, o => o.Value is 99);
    }

    #endregion

    #region User selection flows

    [Fact]
    public async Task SelectDeclaredOption_FromCustomState_AppliesAndRemovesCustom()
    {
        WriteValue(99);

        var (setting, _, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count); // Custom shown

        // Simulate the ComboBox selection of a declared option.
        vm.CurrentValue = 2;

        await WaitUntilAsync(() => Equals(ReadValue(), 2) && !vm.IsLoading);

        Assert.Equal(1, setting.ApplyCount);
        Assert.Equal(2, vm.CurrentValue);
        Assert.Equal(2, vm.Options!.Count); // Custom gone
        Assert.DoesNotContain(vm.Options, o => Equals(o.Value, 99));
    }

    [Fact]
    public async Task SelectDeclaredOption_FromNotSetState_AppliesAndRemovesNotSet()
    {
        DeleteValue();

        var (setting, _, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count); // Not set shown

        vm.CurrentValue = 1;

        await WaitUntilAsync(() => Equals(ReadValue(), 1) && !vm.IsLoading);

        Assert.Equal(1, setting.ApplyCount);
        Assert.Equal(1, vm.CurrentValue);
        Assert.Equal(2, vm.Options!.Count); // Not set gone
        Assert.DoesNotContain(vm.Options, o =>
            ReferenceEquals(o.Value, BaseCustomizeSetting.MissingValueSentinel)
        );
    }

    [Fact]
    public async Task SelectCurrentCustomValue_DoesNotReapply()
    {
        WriteValue(99);

        var (setting, _, vm) = CreateVm();
        await vm.LoadStateAsync();

        // Selecting the already-selected "Custom" option is a synchronous no-op: the
        // value equals the live state, so no apply is queued (IsLoading stays false)
        // and nothing is written.
        vm.CurrentValue = 99;

        Assert.False(vm.IsLoading);
        Assert.Equal(0, setting.ApplyCount);
        Assert.Equal(99, ReadValue());
    }

    [Fact]
    public async Task SelectNotSetOption_DoesNotReapply()
    {
        DeleteValue();

        var (setting, _, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count); // Not set shown

        // Selecting the already-selected "Not set" fallback is a synchronous no-op: the
        // sentinel equals the live state, so no apply is queued (IsLoading stays false)
        // and nothing is written or deleted.
        vm.CurrentValue = BaseCustomizeSetting.MissingValueSentinel;

        Assert.False(vm.IsLoading);
        Assert.Equal(0, setting.ApplyCount);
        Assert.Null(ReadValue());
    }

    [Fact]
    public async Task SelectDeclaredOption_ThenExternalOutOfScopeChange_ShowsCustomAgain()
    {
        WriteValue(99);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();

        // Switch to declared option 1.
        vm.CurrentValue = 1;
        await WaitUntilAsync(() => Equals(ReadValue(), 1) && !vm.IsLoading);
        Assert.Equal(2, vm.Options!.Count);

        // External change pushes the value out of scope again.
        WriteValue(123);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() => Equals(vm.CurrentValue, 123) && vm.Options!.Count == 3);

        Assert.Equal(123, vm.Options[2].Value);
        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionTranslationKey],
            vm.Options[2].DisplayName
        );
    }

    #endregion

    #region Watcher (external edit) flows

    [Fact]
    public async Task Watcher_ExternalChangeToInScope_RemovesCustomOption()
    {
        WriteValue(99);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count);

        WriteValue(2);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() => Equals(vm.CurrentValue, 2) && vm.Options!.Count == 2);

        Assert.Equal(2, vm.CurrentValue);
        Assert.DoesNotContain(vm.Options, o => Equals(o.Value, 99));
    }

    [Fact]
    public async Task Watcher_ExternalChangeToOutOfScope_AddsCustomWithRawValue()
    {
        WriteValue(2);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(2, vm.Options!.Count);

        WriteValue(99);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() => Equals(vm.CurrentValue, 99) && vm.Options!.Count == 3);

        Assert.Equal(99, vm.Options[2].Value);
        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionTranslationKey],
            vm.Options[2].DisplayName
        );
    }

    [Fact]
    public async Task Watcher_ExternalChangeToMissing_ShowsNotSetOption()
    {
        WriteValue(2);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(2, vm.Options!.Count);

        DeleteValue();
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() =>
            ReferenceEquals(vm.CurrentValue, BaseCustomizeSetting.MissingValueSentinel)
            && vm.Options!.Count == 3
        );

        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionNotSetTranslationKey],
            vm.Options[2].DisplayName
        );
        Assert.Same(BaseCustomizeSetting.MissingValueSentinel, vm.Options[2].Value);
    }

    [Fact]
    public async Task Watcher_ExternalChangeFromMissingToInScope_RemovesNotSet()
    {
        DeleteValue();

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count);

        WriteValue(1);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() => Equals(vm.CurrentValue, 1) && vm.Options!.Count == 2);

        Assert.DoesNotContain(vm.Options, o =>
            ReferenceEquals(o.Value, BaseCustomizeSetting.MissingValueSentinel)
        );
    }

    [Fact]
    public async Task Watcher_ExternalChangeWhileCustom_UpdatesCustomValue()
    {
        WriteValue(99);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(99, vm.Options![2].Value);

        WriteValue(123);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() =>
            Equals(vm.CurrentValue, 123) && Equals(vm.Options[2].Value, 123)
        );

        Assert.Equal(3, vm.Options.Count);
        Assert.Equal(
            Loc.Instance[BaseCustomizeSetting.CustomOptionTranslationKey],
            vm.Options[2].DisplayName
        );
    }

    [Fact]
    public async Task Watcher_ExternalChangeFromCustomToInScope_RemovesCustom()
    {
        WriteValue(99);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.Equal(3, vm.Options!.Count);

        WriteValue(1);
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() => Equals(vm.CurrentValue, 1) && vm.Options!.Count == 2);

        Assert.DoesNotContain(vm.Options, o => Equals(o.Value, 99));
    }

    #endregion

    #region Not Set ↔ in-scope transitions (round-trip)

    [Fact]
    public async Task RoundTrip_MissingToDeclared_AppliesWritesValue()
    {
        DeleteValue();

        var (setting, _, vm) = CreateVm();
        await vm.LoadStateAsync();

        vm.CurrentValue = 2;
        await WaitUntilAsync(() => Equals(ReadValue(), 2) && !vm.IsLoading);

        Assert.Equal(1, setting.ApplyCount);
        Assert.Equal(2, ReadValue());
        Assert.Equal(2, vm.CurrentValue);
        Assert.Equal(2, vm.Options!.Count);
    }

    [Fact]
    public async Task RoundTrip_ExternalDeleteAfterDeclared_ShowsNotSet()
    {
        WriteValue(1);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();

        DeleteValue();
        watcher.Raise(TestKeyPath);

        await WaitUntilAsync(() =>
            ReferenceEquals(vm.CurrentValue, BaseCustomizeSetting.MissingValueSentinel)
            && vm.Options!.Count == 3
        );

        Assert.Equal(1, vm.Options![0].Value);
        Assert.Equal(2, vm.Options[1].Value);
        Assert.Same(BaseCustomizeSetting.MissingValueSentinel, vm.Options[2].Value);
    }

    #endregion

    #region Watcher subscription lifecycle

    [Fact]
    public async Task Dispose_UnwatchesAllPaths()
    {
        WriteValue(1);

        var (_, watcher, vm) = CreateVm();
        await vm.LoadStateAsync();
        Assert.NotEmpty(watcher.WatchedPaths);

        vm.Dispose();

        Assert.Equal(
            watcher.WatchedPaths.OrderBy(p => p).ToArray(),
            watcher.UnwatchedPaths.OrderBy(p => p).ToArray()
        );
    }

    #endregion

    #region Error feedback

    [CustomizeSetting(Icon = SymbolRegular.Search24)]
    private sealed class FailingToggleSetting : BaseCustomizeSetting
    {
        public override Task<bool> GetStateAsync() => Task.FromResult(false);

        public override Task<OpResult> ApplyAsync(object? value, OpCall call) =>
            Task.FromResult(OpResult.Fail("Access denied"));
    }

    private sealed class StubSnackbarService : ISnackbarService
    {
        public List<(string Title, string Message, ControlAppearance Appearance)> Shown { get; } =
        [];

        public TimeSpan DefaultTimeOut { get; set; } = TimeSpan.FromSeconds(3);

        public SnackbarPresenter? GetSnackbarPresenter() => null;

        public void SetSnackbarPresenter(SnackbarPresenter presenter) { }

        public void Show(
            string title,
            string message,
            ControlAppearance appearance,
            IconElement? icon,
            TimeSpan timeout
        ) => Shown.Add((title, message, appearance));
    }

    [CustomizeSetting(Icon = SymbolRegular.ArrowForward24)]
    private sealed class TestArrow : Desktop.ShortcutArrow
    {
        protected override Task ExecutePostActionAsync() => Task.CompletedTask;
    }

    [Fact]
    public Task ShortcutArrow_ToggleRestoresDefaultWhenTheRegisteredIconIsGone() =>
        RunInStaThreadAsync(async () =>
        {
            var setting = new TestArrow
            {
                OwnerType = typeof(Desktop),
                RegistryPath = TestKeyPath,
                IconPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.ico"),
            };
            var overlay = new RegistryItem(TestKeyPath, "29", setting.IconPath);
            Assert.True(
                RegistryService.Write(new OpCall { Logger = NullLogger.Instance }, overlay).Ok
            );
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                new FakeRegistryWatcher(),
                TestRunner.New()
            );

            await vm.LoadStateAsync();
            Assert.True(vm.ToggleCommand.CanExecute(null));
            Assert.False(vm.IsEnabled);
            vm.ToggleCommand.Execute(null);

            await WaitUntilAsync(() => vm.IsEnabled && !vm.IsLoading);
            Assert.Equal(RegistryReadState.Missing, RegistryService.ReadValue(overlay).State);
            Assert.False(File.Exists(setting.IconPath));
        });

    [Fact]
    public async Task Toggle_WhenApplyFails_ShowsErrorSnackbar()
    {
        await RunInStaThreadAsync(async () =>
        {
            var setting = new FailingToggleSetting { OwnerType = typeof(FailingToggleSetting) };
            var watcher = new FakeRegistryWatcher();
            var snackbar = new StubSnackbarService();
            var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New(),
                snackbar
            );

            await vm.LoadStateAsync();
            vm.ToggleCommand.Execute(null);

            await WaitUntilAsync(() => snackbar.Shown.Count == 1 && !vm.IsLoading);

            Assert.Equal(
                Loc.Instance["Customize.Snackbar.ApplyFailed.Title"],
                snackbar.Shown[0].Title
            );
            Assert.Contains("Access denied", snackbar.Shown[0].Message);
            Assert.Equal(ControlAppearance.Danger, snackbar.Shown[0].Appearance);
            var subject = ToolSubjects.Customize(setting);
            var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
            Assert.Equal("Failed", record.Outcome);
            Assert.Equal("Access denied", Assert.Single(record.Steps).Error);
            Assert.False(await RevertManager.IsAppliedAsync(subject.Id));
        });
    }

    [CustomizeSetting(Icon = SymbolRegular.Settings24)]
    private sealed class RegistryToggleVmSetting(string path, bool partial) : BaseCustomizeSetting
    {
        public int RefreshCount { get; private set; }
        protected override bool NeedsPostAction => true;

        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            partial
                ?
                [
                    new() { Path = path, Name = RegName },
                    new()
                    {
                        Path = path,
                        Name = "Rejected",
                        OnValues = ["not a DWORD"],
                    },
                ]
                : [new() { Path = path, Name = RegName }];

        protected override Task ExecutePostActionAsync()
        {
            RefreshCount++;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(true, "PartialSuccess", 1, 1)]
    [InlineData(false, "NothingToDo", 0, 0)]
    public Task Toggle_RecordsPartialOrSkipAndOnlyRefreshesAfterMutation(
        bool partial,
        string outcome,
        int changed,
        int failed
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var setting = new RegistryToggleVmSetting(TestKeyPath, partial)
            {
                OwnerType = typeof(RegistryToggleVmSetting),
            };
            var snackbar = new StubSnackbarService();
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                new FakeRegistryWatcher(),
                TestRunner.New(),
                snackbar
            );
            await vm.LoadStateAsync();
            if (!partial)
                WriteValue(1); // It reached target after the last UI read.

            vm.ToggleCommand.Execute(null);
            await WaitUntilAsync(() => !vm.IsLoading);

            var subject = ToolSubjects.Customize(setting);
            var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
            Assert.Equal(outcome, record.Outcome);
            Assert.Equal(changed, record.ChangedCount);
            Assert.Equal(failed, record.FailedCount);
            Assert.Equal(1, ReadValue());
            Assert.Equal(changed, setting.RefreshCount);
            Assert.False(await RevertManager.IsAppliedAsync(subject.Id));
            if (partial)
            {
                Assert.False(vm.IsEnabled);
                Assert.Equal(ControlAppearance.Caution, Assert.Single(snackbar.Shown).Appearance);
            }
            else
            {
                Assert.True(vm.IsEnabled);
                Assert.Equal(ChangeKind.Skip, Assert.Single(record.Steps).Kind);
                Assert.Empty(snackbar.Shown);
            }
        });

    [CustomizeSetting(Icon = SymbolRegular.Settings24)]
    private sealed class StringVmSetting(string path) : BaseCustomizeSetting
    {
        public int ApplyCount { get; private set; }
        public override CustomizeControlType ControlType => CustomizeControlType.String;
        public override object? CurrentValue =>
            RegistryService.Read<object>(new RegistryItem(path, RegName));

        public override Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            ApplyCount++;
            return Task.FromResult(
                RegistryService.Write(call, new RegistryItem(path, RegName, value))
            );
        }
    }

    [Fact]
    public Task DebouncedTextEdit_OnlyWritesAndRecordsTheLastValue() =>
        RunInStaThreadAsync(async () =>
        {
            var setting = new StringVmSetting(TestKeyPath) { OwnerType = typeof(StringVmSetting) };
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                new FakeRegistryWatcher(),
                TestRunner.New()
            );
            await vm.LoadStateAsync();

            vm.CurrentValue = "discarded";
            vm.CurrentValue = "kept";
            await WaitUntilAsync(() => Equals(ReadValue(), "kept") && !vm.IsLoading);

            Assert.Equal(1, setting.ApplyCount);
            var subject = ToolSubjects.Customize(setting);
            var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
            Assert.Equal("Success", record.Outcome);
            Assert.Equal("kept", Assert.Single(record.Steps).NewValue);
            Assert.False(await RevertManager.IsAppliedAsync(subject.Id));
        });

    private static Task RunInStaThreadAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher)
            );
            var frame = new DispatcherFrame();

            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await action();
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
                finally
                {
                    frame.Continue = false;
                }
            });

            Dispatcher.PushFrame(frame);
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    #endregion
}
