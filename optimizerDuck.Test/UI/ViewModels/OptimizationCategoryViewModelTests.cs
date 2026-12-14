using System.ComponentModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using optimizerDuck.Domain.Optimizations.Categories;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Services.Managers;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Optimizer;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class OptimizationCategoryViewModelTests
{
    [Fact]
    public Task FailedFirstScan_RetryKeepsOneItemAndOneStateSubscription() =>
        RunInStaThreadAsync(async () =>
        {
            var scans = 0;
            using var systemInfo = TestSystemInfo.Create(power: () =>
                ++scans == 1 ? throw new InvalidOperationException("first scan") : PowerInfo.Unknown
            );
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddOptimizerApplication(new ConfigurationBuilder().Build());
            services.AddSingleton(systemInfo);
            using var provider = services.BuildServiceProvider();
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

        public void NotifyState() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(State)));
    }
}
