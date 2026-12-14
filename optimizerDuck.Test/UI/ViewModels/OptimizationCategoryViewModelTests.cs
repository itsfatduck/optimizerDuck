using System.ComponentModel;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Optimizer;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class OptimizationCategoryViewModelTests
{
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
            vm.HideApplied = true;
            Assert.Same(replacement, Assert.Single(vm.Optimizations));
            replacement.State.MarkSessionAlreadyOptimal();
            vm.SelectedRiskFilterIndex = 1;
            Assert.Empty(vm.Optimizations);
            vm.HideApplied = false;
            Assert.Equal([second, replacement], vm.Optimizations);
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
