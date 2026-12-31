using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO.Packaging;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using optimizerDuck.Domain.Abstractions;
using optimizerDuck.Domain.Attributes;
using optimizerDuck.Domain.Conditions;
using optimizerDuck.Domain.Customize.Models;
using optimizerDuck.Domain.Execution;
using optimizerDuck.Domain.UI;
using optimizerDuck.Services.Configuration;
using optimizerDuck.Services.History;
using optimizerDuck.Services.System;
using optimizerDuck.Test.Services.OptimizationServices;
using optimizerDuck.Test.TestDoubles;
using optimizerDuck.UI.Pages.Customize;
using optimizerDuck.UI.ViewModels.Customize;
using optimizerDuck.UI.ViewModels.Pages;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;

namespace optimizerDuck.Test.UI.ViewModels;

public sealed partial class CustomizeCategoryViewModelTests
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
        public event EventHandler<string>? RegistryKeyChanged;

        public void Raise() => RegistryKeyChanged?.Invoke(this, nameof(TestSetting));

        public void Watch(string registryPath) { }

        public void Unwatch(string registryPath) { }

        public void Dispose() { }
    }

    private static CustomizeCategoryViewModel CreateViewModel(
        SystemInfoService service,
        IRegistryWatcher watcher,
        ObservableCollection<ICustomizeSetting> settings
    ) =>
        new(
            new FakeCategory { Features = settings },
            NullLoggerFactory.Instance,
            watcher,
            service,
            TestRunner.New()
        );

    [Fact]
    public Task OnNavigatedToAsync_ColdSnapshot_PublishesOnlyLoadedSettings() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var setting = new TestSetting { ToggleState = true };
            var vm = CreateViewModel(service, watcher, [setting]);
            bool? enabledAtFirstPublication = null;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Sections))
                    enabledAtFirstPublication ??= vm.Sections[0].Features[0].IsEnabled;
            };

            try
            {
                await vm.OnNavigatedToAsync();

                Assert.True(enabledAtFirstPublication);
                Assert.Equal(1, setting.Reads);
                Assert.Equal(0, setting.Applies);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
                foreach (var item in vm.Sections.SelectMany(section => section.Features))
                    item.Dispose();
            }
        });

    [Fact]
    public Task OnNavigatedToAsync_ReentryDuringFirstRead_UsesLatestConditions() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var power = PowerInfo.Unknown with { SchemeName = "Test plan" };
            using var service = TestSystemInfo.Create(power: () => power);
            await service.EnsureSnapshotAsync(TestContext.Current.CancellationToken);
            using var watcher = new FakeRegistryWatcher();
            var setting = new PendingSetting { OwnerType = typeof(FakeCategory) };
            var vm = CreateViewModel(service, watcher, [setting]);
            try
            {
                var first = vm.OnNavigatedToAsync();
                vm.SelectedSortByIndex = 1;
                var duringLoad = vm.Sections;
                await vm.OnNavigatedFromAsync();
                power = PowerInfo.Unknown;
                await service.RefreshAsync(TestContext.Current.CancellationToken);
                var second = vm.OnNavigatedToAsync();
                setting.Read.SetResult(true);
                await Task.WhenAll(first, second);

                Assert.Empty(duringLoad);
                Assert.Empty(vm.Sections);
                var item = Assert.Single(Assert.Single(vm.UnsupportedSections).Features);
                Assert.Same(setting, item.Setting);
                Assert.True(item.IsUnsupported);
                Assert.True(item.HasLoaded);
                Assert.False(item.ToggleCommand.CanExecute(null));
            }
            finally
            {
                setting.Read.TrySetResult(false);
                await vm.OnNavigatedFromAsync();
                foreach (var section in vm.Sections.Concat(vm.UnsupportedSections))
                foreach (var item in section.Features)
                    item.Dispose();
            }
        });

    [Fact]
    public Task Reentry_DoesNotLeaveASnapshotListenerOnTheInactivePage() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var vm = CreateViewModel(service, watcher, []);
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
    public Task Reentry_RetainsUnchangedSectionsButReordersChangedSettings() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var vm = CreateViewModel(service, watcher, [new TestSetting(), new TestSetting()]);
            try
            {
                await vm.OnNavigatedToAsync();
                var original = vm.Sections;
                var rows = Assert.Single(original).Features;
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();

                Assert.Same(original, vm.Sections);
                rows[1].IsEnabled = true;
                vm.SelectedSortByIndex = 1;
                Assert.Equal([rows[1], rows[0]], Assert.Single(vm.Sections).Features);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
                foreach (var item in vm.Sections.SelectMany(section => section.Features))
                    item.Dispose();
            }
        });

    [Fact]
    public Task FailedRead_DisablesTogglingUntilReentryRetriesOnlyTheUnreadSetting() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var failed = new TestSetting { FailRead = true };
            var loaded = new TestSetting();
            var vm = CreateViewModel(service, watcher, [failed, loaded]);
            try
            {
                await vm.OnNavigatedToAsync();
                var rows = Assert.Single(vm.Sections).Features;
                var toggle = rows.Single(row => row.Setting == failed).ToggleCommand;
                Assert.False(toggle.CanExecute(null));
                await vm.OnNavigatedFromAsync();

                failed.FailRead = false;
                await vm.OnNavigatedToAsync();
                Assert.True(toggle.CanExecute(null));
                Assert.Equal(2, failed.Reads);
                Assert.Equal(1, loaded.Reads);
                Assert.Equal(0, failed.Applies + loaded.Applies);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
                foreach (var item in vm.Sections.SelectMany(section => section.Features))
                    item.Dispose();
            }
        });

    [Theory]
    [InlineData("ShowThisPc", "Customize.UI.DesktopIcons")]
    [InlineData("TaskbarAlignment", "Customize.UI.TaskbarBehaviors")]
    public Task SearchText_CollapsedGroup_FindsSettingsAndPreservesEditorState(
        string feature,
        string groupTitle
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var setting = new TestSetting { Key = feature, ToggleState = true };
            var vm = CreateViewModel(service, watcher, [setting, new TestSetting()]);
            try
            {
                await vm.OnNavigatedToAsync();
                var section = Assert.Single(vm.Sections);
                using var other = Assert.Single(section.Features);
                var group = Assert.IsType<SettingGroup>(section.Group);
                using var row = Assert.Single(group.Features);
                Assert.Same(setting, row.Setting);
                Assert.Equal(Loc.Instance[groupTitle], group.Title);
                Assert.False(vm.IsGroupExpanded);

                vm.SearchText = group.Title;
                var result = Assert.Single(vm.Sections);
                Assert.Null(result.Group);
                Assert.Same(row, Assert.Single(result.Features));

                vm.SearchText = string.Empty;
                vm.IsGroupExpanded = true;
                vm.SelectedSortByIndex = 1;
                await vm.OnNavigatedFromAsync();
                await vm.OnNavigatedToAsync();

                Assert.True(vm.IsGroupExpanded);
                var restored = Assert.IsType<SettingGroup>(Assert.Single(vm.Sections).Group);
                Assert.Same(row, Assert.Single(restored.Features));
                Assert.True(row.IsEnabled);
                Assert.Equal(1, setting.Reads);
                Assert.Equal(0, setting.Applies);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
            }
        });

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public Task ToggleEditor_WhenStateDoesNotChange_RestoresTheReadback(
        bool fail,
        bool desktopIcon,
        bool automation
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            object key = desktopIcon ? "DesktopIconChoice" : CustomizeControlType.Toggle;
            var template = Assert.IsType<DataTemplate>(LoadEditors()[key]);
            var editor = Assert.IsAssignableFrom<ToggleButton>(template.LoadContent());
            if (desktopIcon)
                Assert.IsAssignableFrom<CheckBox>(editor);
            else
                Assert.IsType<ToggleSwitch>(editor);
            var setting = new TestSetting { FailApply = fail, ToggleState = fail };
            using var watcher = new FakeRegistryWatcher();
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            await vm.LoadStateAsync();
            editor.DataContext = vm;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(vm.ToggleCommand, editor.Command);
            Assert.Equal(setting.ToggleState, editor.IsChecked);
            if (desktopIcon)
                Assert.Equal(
                    vm.Description,
                    System.Windows.Automation.AutomationProperties.GetHelpText(editor)
                );

            await WaitForRowAsync(
                vm,
                () =>
                {
                    if (automation)
                    {
                        var peer = UIElementAutomationPeer.CreatePeerForElement(editor);
                        Assert
                            .IsAssignableFrom<IToggleProvider>(
                                peer.GetPattern(PatternInterface.Toggle)
                            )
                            .Toggle();
                    }
                    else
                    {
                        typeof(ToggleButton)
                            .GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(editor, null);
                    }

                    Assert.False(editor.IsEnabled);
                },
                () => !vm.IsLoading
            );

            Assert.Equal(1, setting.Applies);
            Assert.NotEqual(editor.Dispatcher.Thread.ManagedThreadId, setting.ApplyThread);
            Assert.True(editor.IsEnabled);
            Assert.Equal(setting.ToggleState, vm.IsEnabled);
            Assert.Equal(vm.IsEnabled, editor.IsChecked);
            Assert.NotNull(editor.GetBindingExpression(ToggleButton.IsCheckedProperty));
        });

    [Theory]
    [InlineData(false, Key.Add, Key.OemMinus)]
    [InlineData(true, Key.Subtract, Key.OemPlus)]
    [InlineData(false, Key.OemPlus, Key.Subtract)]
    [InlineData(true, Key.OemMinus, Key.Add)]
    public Task DesktopIconKeys_UseTheSettingCommandAndReadBackTheValue(
        bool initial,
        Key change,
        Key same
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var template = Assert.IsType<DataTemplate>(LoadEditors()["DesktopIconChoice"]);
            var editor = Assert.IsAssignableFrom<CheckBox>(template.LoadContent());
            var setting = new TestSetting { ToggleState = initial, FailApply = true };
            using var watcher = new FakeRegistryWatcher();
            using var row = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            using var source = new HwndSource(new HwndSourceParameters { WindowStyle = 0 });
            void Press(Key key)
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
                {
                    RoutedEvent = Keyboard.KeyDownEvent,
                };
                editor.RaiseEvent(args);
                Assert.True(args.Handled);
            }

            await row.LoadStateAsync();
            editor.DataContext = row;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Press(same);
            Assert.Equal(0, setting.Applies);
            Assert.Equal(initial, editor.IsChecked);

            await WaitForRowAsync(
                row,
                () =>
                {
                    Press(change);
                    Assert.False(editor.IsEnabled);
                    Press(same);
                },
                () => !row.IsLoading
            );
            Assert.Equal(1, setting.Applies);
            Assert.Equal(initial, editor.IsChecked);
            Assert.NotNull(editor.GetBindingExpression(ToggleButton.IsCheckedProperty));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ToggleEditor_UnreadStateBlocksAutomationUntilWatcherOrReentryRecovers(
        bool desktopIcon
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var service = TestSystemInfo.Create();
            using var watcher = new FakeRegistryWatcher();
            var setting = new TestSetting
            {
                Key = desktopIcon ? "ShowThisPc" : null,
                ToggleState = desktopIcon,
                FailRead = true,
                DenyReadAfterWrite = true,
                FirstReadIsStale = desktopIcon,
            };
            var page = CreateViewModel(service, watcher, [setting]);
            try
            {
                await page.OnNavigatedToAsync();
                var section = Assert.Single(page.Sections);
                using var row = desktopIcon
                    ? Assert.Single(Assert.IsType<SettingGroup>(section.Group).Features)
                    : Assert.Single(section.Features);
                object key = desktopIcon ? "DesktopIconChoice" : CustomizeControlType.Toggle;
                var host = new ContentPresenter
                {
                    Content = row,
                    ContentTemplate = Assert.IsType<DataTemplate>(LoadEditors()[key]),
                };
                host.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                host.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                host.ApplyTemplate();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var editor = Assert.IsAssignableFrom<ToggleButton>(
                    VisualTreeHelper.GetChild(host, 0)
                );
                var peer = UIElementAutomationPeer.CreatePeerForElement(editor);
                var provider = Assert.IsAssignableFrom<IToggleProvider>(
                    peer.GetPattern(PatternInterface.Toggle)
                );

                void AssertUnread()
                {
                    editor.ApplyTemplate();
                    Assert.False(row.HasLoaded);
                    Assert.False(row.ToggleCommand.CanExecute(null));
                    Assert.False(editor.IsEnabled);
                    Assert.Null(editor.IsChecked);
                    Assert.Equal(ToggleState.Indeterminate, provider.ToggleState);
                    Assert.Equal(row.Name, peer.GetName());
                    Assert.Equal(Loc.Instance["Common.Unknown"], peer.GetItemStatus());
                    var hint = Assert.IsType<TextBlock>(
                        editor.Template.FindName("Unknown", editor)
                    );
                    Assert.Equal(Loc.Instance["Common.Unknown"], hint.Text);
                    if (desktopIcon)
                    {
                        Assert.Equal(
                            AutomationControlType.CheckBox,
                            peer.GetAutomationControlType()
                        );
                        Assert.Equal(row.Description, peer.GetHelpText());
                        var label = Assert.IsType<ContentPresenter>(
                            editor.Template.FindName("Label", editor)
                        );
                        Assert.Equal(Visibility.Visible, label.Visibility);
                        Assert.Equal(
                            row.Name,
                            Assert.IsAssignableFrom<TextBlock>(label.Content).Text
                        );
                    }
                    Assert.Throws<ElementNotEnabledException>(provider.Toggle);
                    row.ToggleCommand.Execute(null);
                }

                AssertUnread();
                setting.FailRead = false;
                await WaitForRowAsync(row, watcher.Raise, () => row.HasLoaded);
                Assert.True(editor.IsEnabled);
                Assert.Equal(desktopIcon, editor.IsChecked);
                Assert.Empty(peer.GetItemStatus());
                Assert.Equal(0, setting.Applies);

                await WaitForRowAsync(
                    row,
                    () =>
                    {
                        provider.Toggle();
                        Assert.True(row.IsLoading);
                        Assert.Throws<ElementNotEnabledException>(provider.Toggle);
                    },
                    () => !row.IsLoading
                );

                AssertUnread();
                Assert.Equal(!desktopIcon, setting.ToggleState);
                Assert.Equal(1, setting.Applies);
                var subject = ToolSubjects.Customize(setting);
                var record = Assert.IsType<ChangeRecord>(ChangeRecordStore.TryRead(subject.Id));
                Assert.Equal("Success", record.Outcome);
                Assert.Equal(ChangeKind.Irreversible, Assert.Single(record.Steps).Kind);

                await page.OnNavigatedFromAsync();
                setting.FailRead = false;
                await page.OnNavigatedToAsync();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(editor.IsEnabled);
                Assert.Equal(setting.ToggleState, editor.IsChecked);
                Assert.Empty(peer.GetItemStatus());

                setting.FailRead = true;
                await WaitForRowAsync(row, watcher.Raise, () => !row.HasLoaded);
                AssertUnread();
                setting.FailRead = false;
                await WaitForRowAsync(row, watcher.Raise, () => row.HasLoaded);
                Assert.True(editor.IsEnabled);
                Assert.Equal(setting.ToggleState, editor.IsChecked);
                Assert.Equal(1, setting.Applies);
            }
            finally
            {
                await page.OnNavigatedFromAsync();
            }
        });

    [CustomizeSetting(Icon = SymbolRegular.Settings24)]
    private sealed class WatchedToggle(string path, string name) : BaseCustomizeSetting
    {
        protected override IEnumerable<RegistryToggle> RegistryToggles =>
            [new() { Path = path, Name = name }];
    }

    [Fact]
    public Task RegistryBurst_RefreshesTheLoadedToggleAndKeepsItOnReentry() =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            using var registry = new TestRegistryKey();
            using var key = Registry.CurrentUser.CreateSubKey(registry.NativePath);
            key.SetValue("First", 0);
            key.SetValue("Second", 0);
            using var service = TestSystemInfo.Create();
            using var watcher = new RegistryWatcher(NullLogger<RegistryWatcher>.Instance);
            var first = new WatchedToggle(registry.Path, "First")
            {
                OwnerType = typeof(FakeCategory),
            };
            var second = new WatchedToggle(registry.Path, "Second")
            {
                OwnerType = typeof(FakeCategory),
            };
            var page = CreateViewModel(service, watcher, [first, second]);
            try
            {
                await page.OnNavigatedToAsync();
                var rows = Assert.Single(page.Sections).Features;
                var sibling = rows.Single(row => row.Setting == first);
                var target = rows.Single(row => row.Setting == second);
                var template = (DataTemplate)LoadEditors()[CustomizeControlType.Toggle];
                var editor = Assert.IsType<ToggleSwitch>(template.LoadContent());
                editor.DataContext = target;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(editor.IsChecked);

                await WaitForRowAsync(
                    target,
                    () => key.SetValue("Second", 1),
                    () => target.IsEnabled
                );
                Assert.True(editor.IsChecked);

                await Task.WhenAll(
                    WaitForRowAsync(
                        sibling,
                        () => key.SetValue("First", 1),
                        () => sibling.IsEnabled
                    ),
                    WaitForRowAsync(
                        target,
                        () => key.SetValue("Second", 0),
                        () => !target.IsEnabled
                    )
                );
                Assert.False(editor.IsChecked);

                await page.OnNavigatedFromAsync();
                await page.OnNavigatedToAsync();
                Assert.Contains(target, Assert.Single(page.Sections).Features);
                Assert.True(sibling.IsEnabled);
                Assert.False(target.IsEnabled);
                Assert.False(editor.IsChecked);
                Assert.Equal(0, key.GetValue("Second"));
            }
            finally
            {
                await page.OnNavigatedFromAsync();
                foreach (var item in page.Sections.SelectMany(section => section.Features))
                    item.Dispose();
            }
        });

    private static async Task WaitForRowAsync(
        CustomizeItemViewModel row,
        Action request,
        Func<bool> ready
    )
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (ready())
                changed.TrySetResult();
        }

        row.PropertyChanged += OnChanged;
        try
        {
            request();
            await changed.Task.WaitAsync(
                TimeSpan.FromSeconds(10),
                TestContext.Current.CancellationToken
            );
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            row.PropertyChanged -= OnChanged;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LateWatcherResult_CannotReplaceANewerRead(bool failed) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var delayed = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var setting = new TestSetting { PendingRefresh = delayed.Task };
            using var watcher = new FakeRegistryWatcher();
            using var row = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            await row.LoadStateAsync();
            var older = row.RefreshFromRegistryAsync();
            setting.ToggleState = true;
            await row.LoadStateAsync();
            if (failed)
                delayed.SetException(new InvalidOperationException("Stale read"));
            else
                delayed.SetResult(false);
            await older;
            Assert.True(row.HasLoaded);
            Assert.True(row.IsEnabled);
            Assert.True(row.ToggleCommand.CanExecute(null));
            Assert.Equal(0, setting.Applies);
        });

    [Theory]
    [InlineData(CustomizeControlType.Dropdown, 2)]
    [InlineData(CustomizeControlType.Option, 1)]
    [InlineData(CustomizeControlType.NumberInt, 8)]
    [InlineData(CustomizeControlType.NumberFloat, 7.5)]
    [InlineData(CustomizeControlType.String, "second")]
    public Task Editor_ReadFailureBlocksEditsUntilRetry(CustomizeControlType type, object value) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var template = Assert.IsType<DataTemplate>(LoadEditors()[type]);
            var editor = Assert.IsAssignableFrom<Control>(template.LoadContent());
            using var watcher = new FakeRegistryWatcher();
            var setting = new TestSetting(type, value) { FailRead = true };
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            editor.DataContext = vm;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(editor.IsEnabled);

            await vm.LoadStateAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(editor.IsEnabled);
            Assert.Null(vm.CurrentValue);

            setting.FailRead = false;
            await vm.LoadStateAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(editor.IsEnabled);
            Assert.Equal(vm.Name, AutomationProperties.GetName(editor));
            Assert.Equal(value, vm.CurrentValue);
            if (editor is Selector selector)
                Assert.Equal(value, selector.SelectedValue);
            else if (editor is NumberBox number)
                Assert.Equal(Convert.ToDouble(value), number.Value);
            else
                Assert.Equal(value, Assert.IsType<TextBox>(editor).Text);

            var next = new TestSetting(type, value) { OwnerType = typeof(TestSetting) };
            using var unread = new CustomizeItemViewModel(
                next,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            editor.DataContext = unread;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.NotEqual(vm.Name, unread.Name);
            Assert.Equal(unread.Name, AutomationProperties.GetName(editor));
            Assert.False(editor.IsEnabled);
            Assert.Null(unread.CurrentValue);
            Assert.Equal(0, setting.Applies + next.Applies);
        });

    [Theory]
    [InlineData(BaseCustomizeSetting.CustomOptionTranslationKey)]
    [InlineData(BaseCustomizeSetting.CustomOptionNotSetTranslationKey)]
    [InlineData("Common.Unknown")]
    public Task Dropdown_UnreadHintNeverReplacesTheActualSelection(string key) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var type = CustomizeControlType.Dropdown;
            var template = Assert.IsType<DataTemplate>(LoadEditors()[type]);
            var editor = Assert.IsType<ComboBox>(template.LoadContent());
            object value = key switch
            {
                BaseCustomizeSetting.CustomOptionTranslationKey => 99,
                BaseCustomizeSetting.CustomOptionNotSetTranslationKey =>
                    BaseCustomizeSetting.MissingValueSentinel,
                _ => new object(),
            };
            var option = new SettingOption(Loc.Instance[key], value);
            var setting = new TestSetting(type, value) { FailRead = true, Fallback = option };
            using var watcher = new FakeRegistryWatcher();
            using var vm = new CustomizeItemViewModel(
                setting,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            var window = new Window
            {
                Content = editor,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            try
            {
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                editor.DataContext = vm;
                window.Show();
                await vm.LoadStateAsync();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(vm.CurrentValue);
                Assert.Empty(editor.Items);
                Assert.Null(editor.SelectedItem);
                var hint = Assert.IsAssignableFrom<TextBlock>(
                    editor.Template.FindName("Placeholder", editor)
                );
                Assert.True(hint.IsVisible);
                Assert.Equal(Loc.Instance["Common.Unknown"], hint.Text);

                setting.FailRead = false;
                await vm.LoadStateAsync();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.False(hint.IsVisible);
                Assert.Same(value, vm.CurrentValue);
                Assert.Same(option, editor.SelectedItem);
                Assert.Equal(0, setting.Applies);
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(CustomizeControlType.Option, CustomizeControlType.String)]
    [InlineData(CustomizeControlType.Dropdown, CustomizeControlType.Dropdown)]
    [InlineData(CustomizeControlType.Option, CustomizeControlType.Option)]
    public Task RecycledEditor_DropsOldSelectionBeforeBindingAnIncompatibleValue(
        CustomizeControlType from,
        CustomizeControlType to
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var choice = new TestSetting(from, 1);
            var text = new TestSetting(to, "second");
            using var watcher = new FakeRegistryWatcher();
            using var first = new CustomizeItemViewModel(
                choice,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            using var second = new CustomizeItemViewModel(
                text,
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            );
            await first.LoadStateAsync();
            await second.LoadStateAsync();
            var host = new ContentPresenter
            {
                Resources = LoadEditors(),
                ContentTemplateSelector = new SettingEditorSelector(),
                Content = first,
            };

            var changes = 0;
            second.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(second.CurrentValue))
                    changes++;
            };

            host.ApplyTemplate();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var options = Assert.IsAssignableFrom<Selector>(VisualTreeHelper.GetChild(host, 0));
            Assert.Equal(1, options.SelectedValue);

            // A stale selector tries to convert "second" to an integer on a context change.
            host.Content = second;
            host.ApplyTemplate();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var editor = VisualTreeHelper.GetChild(host, 0);
            if (to == CustomizeControlType.String)
                Assert.Equal("second", Assert.IsType<TextBox>(editor).Text);
            else
                Assert.Equal("second", Assert.IsAssignableFrom<Selector>(editor).SelectedValue);
            Assert.Equal(0, changes);
            Assert.Equal(0, choice.Applies + text.Applies);
        });

    [Theory]
    [InlineData(CustomizeControlType.NumberInt, 8)]
    [InlineData(CustomizeControlType.NumberFloat, 7.5)]
    public Task NumberEditor_UpdatesWithTheDeclaredTypeOnLostFocus(
        CustomizeControlType type,
        object expected
    ) =>
        StaThread.RunInStaThreadAsync(async () =>
        {
            var template = Assert.IsType<DataTemplate>(LoadEditors()[type]);
            var editor = Assert.IsType<NumberBox>(template.LoadContent());
            using var watcher = new FakeRegistryWatcher();
            using var vm = new CustomizeItemViewModel(
                new TestSetting(type, 4),
                NullLoggerFactory.Instance,
                watcher,
                TestRunner.New()
            )
            {
                CurrentValue = 4,
            };
            editor.DataContext = vm;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            editor.SetCurrentValue(NumberBox.ValueProperty, 7.5);
            Assert.Equal(4, vm.CurrentValue);
            editor.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Assert.Equal(expected, vm.CurrentValue);
        });

    [Theory]
    [InlineData(CustomizeControlType.NumberInt, 8)]
    [InlineData(CustomizeControlType.NumberFloat, 7.5)]
    public Task NumberEditor_RebindingToAnUnreadSettingDropsThePendingValue(
        CustomizeControlType type,
        object value
    ) =>
        StaThread
            .RunInStaThreadAsync(async () =>
            {
                var template = Assert.IsType<DataTemplate>(LoadEditors()[type]);
                var editor = Assert.IsType<NumberBox>(template.LoadContent());
                var scope = new Grid { Children = { editor } };
                FocusManager.SetIsFocusScope(scope, true);
                using var watcher = new FakeRegistryWatcher();
                var original = new TestSetting(type, value);
                var unread = new TestSetting(type, value) { FailRead = true };
                using var first = new CustomizeItemViewModel(
                    original,
                    NullLoggerFactory.Instance,
                    watcher,
                    TestRunner.New()
                );
                using var second = new CustomizeItemViewModel(
                    unread,
                    NullLoggerFactory.Instance,
                    watcher,
                    TestRunner.New()
                );
                await first.LoadStateAsync();
                await second.LoadStateAsync();
                editor.DataContext = first;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                FocusManager.SetFocusedElement(scope, editor);
                Assert.True(editor.IsFocused);
                editor.SetCurrentValue(NumberBox.ValueProperty, 12d);
                Assert.Equal(value, first.CurrentValue);

                editor.DataContext = second;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(editor.Value);
                FocusManager.SetFocusedElement(scope, null);
                Assert.Null(second.CurrentValue);

                unread.FailRead = false;
                await second.LoadStateAsync();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(Convert.ToDouble(value), editor.Value);
                Assert.Equal(value, first.CurrentValue);
                Assert.Equal(value, second.CurrentValue);
                Assert.Equal(0, original.Applies + unread.Applies);
            })
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private static ResourceDictionary LoadEditors()
    {
        _ = PackUriHelper.UriSchemePack;
        return new ResourceDictionary
        {
            Source = new Uri(
                "pack://application:,,,/optimizerDuck;component/UI/Pages/Customize/Categories/SettingEditors.xaml"
            ),
        };
    }

    [CustomizeSetting(Icon = SymbolRegular.Settings24, Condition = typeof(RequiresPowerPlan))]
    private sealed class PendingSetting : BaseCustomizeSetting
    {
        public TaskCompletionSource<bool> Read { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<bool> GetStateAsync() => Read.Task;
    }

    private sealed class RequiresPowerPlan : ICondition
    {
        public ConditionResult Evaluate(SystemInfo snapshot) =>
            snapshot.Power.SchemeName is null
                ? ConditionResult.Unsupported(() => "Power plan", () => "No active plan")
                : ConditionResult.Available;
    }

    [CustomizeSetting(Icon = SymbolRegular.Settings24)]
    private sealed class TestSetting : BaseCustomizeSetting, ICustomizeSetting
    {
        public string? Key { get; init; }
        string ICustomizeSetting.FeatureKey => Key ?? FeatureKey;

        public TestSetting(
            CustomizeControlType type = CustomizeControlType.Toggle,
            object? value = null
        )
        {
            OwnerType = typeof(FakeCategory);
            ControlType = type;
            CurrentValue = value;
        }

        public int Applies { get; private set; }
        public int ApplyThread { get; private set; }
        public override CustomizeControlType ControlType { get; }
        public override object? CurrentValue { get; }
        public SettingOption? Fallback { get; init; }
        public override IReadOnlyList<SettingOption>? Options =>
            ControlType switch
            {
                CustomizeControlType.Dropdown when Fallback is { } fallback =>
                [
                    new("One", 1),
                    fallback,
                ],
                CustomizeControlType.Dropdown
                or CustomizeControlType.Option when CurrentValue is string =>
                [
                    new("Text", "second"),
                ],
                CustomizeControlType.Dropdown or CustomizeControlType.Option =>
                [
                    new("One", 1),
                    new("Two", 2),
                ],
                _ => null,
            };

        public int Reads { get; private set; }
        public bool FailRead { get; set; }
        public bool FailApply { get; init; }
        public bool ToggleState { get; set; }
        private bool? _staleRead;
        public bool FirstReadIsStale { get; init; }
        public bool DenyReadAfterWrite { get; init; }
        public Task<bool>? PendingRefresh { get; init; }

        protected override IReadOnlyList<string> GetWatchedRegistryPaths() => [nameof(TestSetting)];

        Task<bool> ICustomizeSetting.GetStateWithRetryAsync(int maxRetries, int delayMs) =>
            PendingRefresh ?? GetStateWithRetryAsync(maxRetries, delayMs);

        public override Task<bool> GetStateAsync()
        {
            Reads++;
            if (_staleRead is bool stale)
            {
                _staleRead = null;
                return Task.FromResult(stale);
            }
            if (FailRead)
                throw new InvalidOperationException("Unread setting");
            return Task.FromResult(ToggleState);
        }

        public override Task<OpResult> ApplyAsync(object? value, OpCall call)
        {
            ApplyThread = Environment.CurrentManagedThreadId;
            Applies++;
            if (DenyReadAfterWrite)
            {
                if (FirstReadIsStale)
                    _staleRead = ToggleState;
                ToggleState = (bool)value!;
                call.Changes.AddIrreversible(FeatureKey, LogName);
                FailRead = true;
            }
            return Task.FromResult(FailApply ? OpResult.Fail("Write failed") : OpResult.Success());
        }
    }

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
