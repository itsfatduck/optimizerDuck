using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using optimizerDuck.Common.Helpers;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Domain.Optimizations.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.Optimization;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Optimizer;
using Wpf.Ui;
using static optimizerDuck.Test.UI.StaThread;
using ContentDialog = Wpf.Ui.Controls.ContentDialog;
using ContentDialogHost = Wpf.Ui.Controls.ContentDialogHost;
using ContentDialogResult = Wpf.Ui.Controls.ContentDialogResult;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class OptimizationCategoryViewModelTests
{
    [Fact]
    public Task OnNavigatedToAsync_ColdSnapshot_PublishesAfterStateProbe() =>
        RunInStaThreadAsync(async () =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var item = new ObservableOptimization { AtTarget = true };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                new Performance { Optimizations = [item] }
            );
            bool? atTargetWhenShown = null;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Optimizations))
                    atTargetWhenShown ??= item.State.IsAlreadyOptimal;
            };

            try
            {
                await vm.OnNavigatedToAsync();

                Assert.True(atTargetWhenShown);
                Assert.Same(item, Assert.Single(vm.Optimizations));
                Assert.Equal(1, item.Probes);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task Revisit_ProbesOnceAndKeepsUnchangedItemsWithoutReset() =>
        RunInStaThreadAsync(async () =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var item = new ObservableOptimization();
            var category = new Performance { Optimizations = [item] };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                category
            );
            try
            {
                await vm.OnNavigatedToAsync();
                await vm.OnNavigatedFromAsync();
                var original = vm.Optimizations;
                var changes = 0;
                original.CollectionChanged += (_, _) => changes++;
                Assert.Equal(1, item.Probes);

                item.AtTarget = true;
                await Assert.PropertyChangedAsync(
                    vm,
                    nameof(vm.HasAppliedOptimizations),
                    vm.OnNavigatedToAsync
                );

                Assert.Equal(2, item.Probes);
                Assert.True(item.State.IsAlreadyOptimal);
                Assert.True(vm.HasAppliedOptimizations);
                Assert.Same(original, vm.Optimizations);
                Assert.Equal(0, changes);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task Filter_ArabicPhrasesMatchAcrossUnitDirectionMarks() =>
        RunInStaThreadAsync(() =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var original = Loc.CurrentCulture;
            try
            {
                Loc.Instance.ChangeCulture(CultureInfo.GetCultureInfo("ar-SA"));
                var item = new Performance.LiftWebDavFileSizeLimit
                {
                    OwnerType = typeof(Performance),
                };
                var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                    provider,
                    new Performance { Optimizations = [item] }
                );

                vm.SearchText = "رفع حد 50 MB";
                Assert.Same(item, Assert.Single(vm.Optimizations));
                vm.SearchText = "من 50 MB";
                Assert.Same(item, Assert.Single(vm.Optimizations));
                vm.SearchText = "من 500 MB";
                Assert.Empty(vm.Optimizations);
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
            }

            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public Task StatusSort_HoldsPositionUntilExplicitSort(int sort) =>
        RunInStaThreadAsync(() =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var first = new MockOptimization(Guid.NewGuid());
            var second = new MockOptimization(Guid.NewGuid());
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                new Performance { Optimizations = [first, second] }
            );
            vm.SelectedSortByIndex = 2;
            vm.SelectedSortByIndex = sort;
            var cards = vm.OrderedOptimizations;

            second.State.IsApplied = true;
            vm.HideApplied = true;
            Assert.Same(first, Assert.Single(vm.Optimizations));
            vm.HideApplied = false;
            Assert.Same(cards, vm.OrderedOptimizations);
            Assert.Equal([first, second], vm.Optimizations);

            vm.SelectedSortByIndex = sort == 0 ? 3 : 0;
            Assert.Equal([second, first], vm.Optimizations);
            second.State.IsApplied = false;
            vm.SelectedRiskFilterIndex = 1;
            Assert.Equal([second, first], vm.Optimizations);
            return Task.CompletedTask;
        });

    [Fact]
    public Task Filter_ReplacesChangedInstancesAndTracksOrderAndVisibility() =>
        RunInStaThreadAsync(() =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var first = new MockOptimization(Guid.NewGuid());
            var second = new MockOptimization(Guid.NewGuid());
            var category = new Performance { Optimizations = [first, second] };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                category
            );
            vm.SelectedSortByIndex = 2;
            var replacement = new MockOptimization(first.Id);
            category.Optimizations[0] = replacement;
            vm.SelectedSortByIndex = 3;
            Assert.Same(replacement, vm.Optimizations[0]);

            second.State.IsApplied = true;
            vm.SelectedSortByIndex = 0;
            Assert.Equal([second, replacement], vm.Optimizations);
            var cards = vm.OrderedOptimizations;
            Assert.Equal([second, replacement], cards);
            vm.HideApplied = true;
            Assert.Same(replacement, Assert.Single(vm.Optimizations));
            Assert.Same(replacement, Assert.Single(vm.VisibleCards));
            Assert.Same(cards, vm.OrderedOptimizations);
            replacement.State.MarkSessionAlreadyOptimal();
            vm.SelectedRiskFilterIndex = 1;
            Assert.Empty(vm.Optimizations);
            Assert.Empty(vm.VisibleCards);
            Assert.Same(cards, vm.OrderedOptimizations);
            vm.HideApplied = false;
            Assert.Equal([second, replacement], vm.Optimizations);
            Assert.Same(cards, vm.OrderedOptimizations);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("")]
    [InlineData("42")]
    [InlineData(null)]
    public Task AppliedTooltip_LanguageChangeRefreshesExistingBinding(string? summary) =>
        RunInStaThreadAsync(() =>
        {
            var original = Loc.CurrentCulture;
            try
            {
                Loc.Instance.ChangeCulture(new CultureInfo("en-US"));
                var item = new MockOptimization(Guid.NewGuid());
                if (summary is null)
                    item.State.SetAppliedRecord(
                        new ChangeRecord { Steps = [new() { Kind = ChangeKind.Change }] }
                    );
                else
                    item.State.AppliedSummary = summary;
                var badge = new TextBlock { DataContext = item };
                badge.SetBinding(TextBlock.ToolTipProperty, new Binding("State.AppliedTooltip"));
                var english = badge.ToolTip;
                Loc.Instance.ChangeCulture(new CultureInfo("vi-VN"));
                Assert.NotEqual(english, item.State.AppliedTooltip);
                Assert.Equal(item.State.AppliedTooltip, badge.ToolTip);
                Assert.Equal(
                    summary ?? Loc.Instance["Optimizer.UI.State.Applied.Summary", 1, 0, 0, 0],
                    item.State.AppliedSummary
                );
                Loc.Instance.ChangeCulture(new CultureInfo("en-US"));
                Assert.Equal(english, badge.ToolTip);
            }
            finally
            {
                Loc.Instance.ChangeCulture(original);
            }
            return Task.CompletedTask;
        });

    private static ServiceProvider CreateProvider(SystemInfoService systemInfo)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimizerApplication(new ConfigurationBuilder().Build());
        services.AddSingleton(systemInfo);
        return services.BuildServiceProvider();
    }

    [Fact]
    public Task FailedFirstScan_RetryKeepsOneItemAndOneStateSubscription() =>
        RunInStaThreadAsync(async () =>
        {
            var scans = 0;
            using var systemInfo = TestSystemInfo.Create(power: () =>
                ++scans == 1 ? throw new InvalidOperationException("first scan") : PowerInfo.Unknown
            );
            using var provider = CreateProvider(systemInfo);
            var item = new ObservableOptimization();
            var category = new Performance { Optimizations = [item] };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                category
            );
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(vm.OnNavigatedToAsync);
                Assert.False(vm.IsLoading);
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();
                Assert.Same(item, Assert.Single(vm.Optimizations));
                var changes = 0;
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(vm.HasAppliedOptimizations))
                        changes++;
                };
                item.NotifyState();
                Assert.Equal(1, changes);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public Task Recall_CancelShowsTheLossOfSnapshotsAndDoesNotApply() =>
        RunInStaThreadAsync(async () =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var host = new ContentDialogHost();
            provider.GetRequiredService<IContentDialogService>().SetDialogHost(host);
            var item = new DisableRecall { OwnerType = typeof(AI) };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                new AI { Optimizations = [item] }
            );

            var toggle = vm.ToggleOptimizationCommand.ExecuteAsync(item);
            var dialog = Assert.IsType<ContentDialog>(host.Content);
            var content = Assert.IsType<StackPanel>(dialog.Content);
            var warning = Assert.Single(content.Children.OfType<Wpf.Ui.Controls.InfoBar>());
            Assert.True(warning.IsOpen);
            Assert.NotEmpty(item.TradeOff);
            Assert.Equal(item.TradeOff, warning.Message);
            Assert.Equal(Wpf.Ui.Controls.ContentDialogButton.Close, dialog.DefaultButton);

            dialog.Hide();
            await toggle.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(item.Attempted);
            Assert.False(vm.IsProcessing);
            Assert.True(vm.ToggleOptimizationCommand.CanExecute(item));
        });

    [Optimization(
        Id = "80acc110-f69e-43b6-81f6-853447980baf",
        Risk = OptimizationRisk.Moderate,
        Tags = OptimizationTags.Privacy
    )]
    private sealed class DisableRecall : AI.DisableRecall
    {
        public bool Attempted { get; private set; }

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Attempted = true;
            throw new InvalidOperationException("Cancel must leave Recall unchanged.");
        }
    }

    [Fact]
    public Task ReplacedConfirmation_ReleasesTheToggleWithoutApplying() =>
        RunInStaThreadAsync(async () =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var dialogs = provider.GetRequiredService<IContentDialogService>();
            var host = new ContentDialogHost();
            dialogs.SetDialogHost(host);

            var item = new ConfirmationRequired { OwnerType = typeof(Performance) };
            var category = new Performance { Optimizations = [item] };
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                category
            );
            var command = vm.ToggleOptimizationCommand;
            var toggle = command.ExecuteAsync(item);
            var confirmation = Assert.IsType<ContentDialog>(host.Content);
            Assert.False(confirmation.IsLoaded);
            Assert.True(vm.IsProcessing);
            Assert.False(command.CanExecute(item));

            var next = new ContentDialog { Content = "Another operation" };
            var token = TestContext.Current.CancellationToken;
            var timeout = TimeSpan.FromSeconds(30);
            var pending = dialogs.ShowAsync(next, token);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(toggle.IsCompletedSuccessfully);
            await toggle;
            Assert.False(vm.IsProcessing);
            Assert.True(command.CanExecute(item));
            Assert.Same(next, host.Content);
            next.Hide(ContentDialogResult.Primary);
            Assert.Equal(ContentDialogResult.Primary, await pending.WaitAsync(timeout, token));
            Assert.False(item.Attempted);

            var retry = command.ExecuteAsync(item);
            Assert.IsType<ContentDialog>(host.Content).Hide();
            await retry.WaitAsync(timeout, token);
            Assert.False(item.Attempted);
            Assert.False(vm.IsProcessing);
        });

    [Optimization(
        Id = "e6773946-f139-43c8-aac8-ca762c19c764",
        Risk = OptimizationRisk.Risky,
        Tags = OptimizationTags.System
    )]
    private sealed class ConfirmationRequired : BaseOptimization
    {
        public override string Name => "Test confirmation";
        public bool Attempted { get; private set; }

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Attempted = true;
            throw new InvalidOperationException(
                "A displaced confirmation must not apply anything."
            );
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task UnchangedToggle_ReflectsTheAvailableActionAfterFailureOrRefusal(
        bool undo,
        bool refused
    ) =>
        RunInStaThreadAsync(async () =>
        {
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            provider.GetRequiredService<OptimizationService>().WasRequestedRestorePoint = true;
            provider
                .GetRequiredService<ISnackbarService>()
                .SetSnackbarPresenter(new Wpf.Ui.Controls.SnackbarPresenter());
            provider
                .GetRequiredService<IContentDialogService>()
                .SetDialogHost(new ContentDialogHost());
            var item = new UnchangedOptimization(undo, refused);
            if (undo)
            {
                Directory.CreateDirectory(Shared.RevertDirectory);
                await File.WriteAllTextAsync(
                    Path.Combine(Shared.RevertDirectory, $"{item.Id}.json"),
                    "{",
                    TestContext.Current.CancellationToken
                );
            }
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                new Performance { Optimizations = [item] }
            );
            var toggle = new Wpf.Ui.Controls.ToggleSwitch
            {
                Command = vm.ToggleOptimizationCommand,
                CommandParameter = item,
            };
            toggle.SetBinding(
                Wpf.Ui.Controls.ToggleSwitch.IsCheckedProperty,
                new Binding(nameof(item.State.IsUndoSelected))
                {
                    Source = item.State,
                    Mode = BindingMode.OneWay,
                }
            );
            await vm.OnNavigatedToAsync();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var peer = UIElementAutomationPeer.CreatePeerForElement(toggle);
                var automation = Assert.IsAssignableFrom<IToggleProvider>(
                    peer.GetPattern(PatternInterface.Toggle)
                );
                var expected = undo ? ToggleState.On : ToggleState.Off;
                Assert.Equal(expected, automation.ToggleState);
                automation.Toggle();
                await Assert
                    .IsAssignableFrom<Task>(vm.ToggleOptimizationCommand.ExecutionTask)
                    .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(undo ? 0 : 1, item.Attempts);
                Assert.Equal(expected, automation.ToggleState);
                Assert.Equal(undo, toggle.IsChecked);
                Assert.True(item.State.ShowToggle);
                Assert.False(item.State.IsAlreadyOptimal);
                Assert.Equal(undo, item.State.IsUndoSelected);
                Assert.True(vm.ToggleOptimizationCommand.CanExecute(item));
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    private sealed class UnchangedOptimization(bool undo, bool refused) : StubOptimization
    {
        public int Attempts { get; private set; }

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<bool?>(undo ? null : false);

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Attempts++;
            if (refused)
                context.Changes.AddRefused(Name, "Unavailable");
            else
                context.Changes.Add(Name, "Write", false, error: "Failed");
            return Task.FromResult(context.Changes.ToApplyResult());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PendingOptions_DoNotReplaceANewerDialogOrFollowTheUserOffPage(bool leave) =>
        RunInStaThreadAsync(async () =>
        {
            using var systemInfo = TestSystemInfo.Create();
            using var provider = CreateProvider(systemInfo);
            var dialogs = provider.GetRequiredService<IContentDialogService>();
            var host = new ContentDialogHost();
            dialogs.SetDialogHost(host);
            var token = TestContext.Current.CancellationToken;
            var timeout = TimeSpan.FromSeconds(10);
            using var release = new ManualResetEventSlim();
            var item = new SlowOptions(release);
            var vm = ActivatorUtilities.CreateInstance<OptimizationCategoryViewModel>(
                provider,
                new Performance { Optimizations = [item] }
            );

            await vm.OnNavigatedToAsync();
            var operation = vm.ToggleOptimizationCommand.ExecuteAsync(item);
            var newer = new ContentDialog();
            Task<ContentDialogResult>? pending = null;
            try
            {
                await item.Pending.Task.WaitAsync(timeout, token);
                Assert.False(vm.ShowDetailsCommand.CanExecute(item));
                if (leave)
                    await vm.OnNavigatedFromAsync();
                else
                    pending = dialogs.ShowAsync(newer, token);
                release.Set();
                await operation.WaitAsync(timeout, token);
                Assert.False(vm.IsProcessing);
                Assert.Same(leave ? null : newer, host.Content);
                Assert.False(item.Attempted);
            }
            finally
            {
                release.Set();
                if (host.Content is ContentDialog dialog)
                    dialog.Hide();
                if (pending is not null)
                    await pending.WaitAsync(timeout, token);
                if (!leave)
                    await vm.OnNavigatedFromAsync();
            }
        });

    private sealed class SlowOptions(ManualResetEventSlim release)
        : StubOptimization,
            IConfigurableOptimization
    {
        public TaskCompletionSource Pending { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Attempted { get; private set; }

        public IReadOnlyList<OptimizationOption> GetOptions(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? previousSelections = null
        )
        {
            Pending.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken))
                throw new TimeoutException();
            return [];
        }

        public override Task<ApplyResult> ApplyAsync(
            IProgress<ProcessingProgress> progress,
            OptimizationContext context
        )
        {
            Attempted = true;
            return Task.FromResult(ApplyResult.True());
        }
    }

    private sealed class ObservableOptimization()
        : MockOptimization(Guid.NewGuid()),
            INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public int Probes { get; private set; }
        public bool AtTarget { get; set; }

        public override Task<bool?> IsSystemAtTargetAsync(
            SystemInfo snapshot,
            IReadOnlyDictionary<string, string>? appliedOptions = null,
            CancellationToken cancellationToken = default
        )
        {
            Probes++;
            return Task.FromResult<bool?>(AtTarget);
        }

        public void NotifyState() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
    }
}
