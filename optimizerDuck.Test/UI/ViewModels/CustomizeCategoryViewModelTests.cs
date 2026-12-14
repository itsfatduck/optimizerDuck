using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.System;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.ViewModels.Pages;
using Wpf.Ui.Controls;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed class CustomizeCategoryViewModelTests
{
    private sealed class FakeCategory : ICustomizeCategory
    {
        public string Name => "Test";
        public string Description => "Test";
        public SymbolRegular Icon { get; init; } = SymbolRegular.Settings24;
        public CustomizeOrder Order { get; init; }
        public ObservableCollection<ICustomizeSetting> Features { get; init; } = [];
    }

    private sealed class FakeRegistryWatcher : IRegistryWatcher
    {
        // The view model only subscribes to this; the fake never raises it, so it needs no
        // backing field and no warning about one.
        public event EventHandler<string>? RegistryKeyChanged
        {
            add { }
            remove { }
        }

        public void Watch(string registryPath) { }

        public void Unwatch(string registryPath) { }

        public void Dispose() { }
    }

    [Fact]
    public Task Reentry_DoesNotLeaveASnapshotListenerOnTheInactivePage() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var vm = new CustomizeCategoryViewModel(
                new FakeCategory(),
                NullLoggerFactory.Instance,
                watcher,
                service,
                TestRunner.New()
            );
            try
            {
                await vm.OnNavigatedToAsync();
                await vm.OnNavigatedToAsync();
                await vm.OnNavigatedFromAsync();
                var previousSections = vm.UnsupportedSections;
                await service.RefreshAsync(TestContext.Current.CancellationToken);
                Assert.Same(previousSections, vm.UnsupportedSections);

                await vm.OnNavigatedToAsync();
                Assert.NotSame(previousSections, vm.UnsupportedSections);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Fact]
    public void SettingCountNotifiesHeader()
    {
        var vm = new CustomizeCategoryViewModel(
            new FakeCategory(),
            NullLoggerFactory.Instance,
            new FakeRegistryWatcher(),
            new SystemInfoService(NullLogger<SystemInfoService>.Instance),
            TestRunner.New()
        );

        var notified = new List<string>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName!);

        vm.UnsupportedSettingsCount = 1;

        Assert.Contains(nameof(CustomizeCategoryViewModel.UnsupportedSettingsHeader), notified);
        Assert.Contains("(1)", vm.UnsupportedSettingsHeader);
    }
}
