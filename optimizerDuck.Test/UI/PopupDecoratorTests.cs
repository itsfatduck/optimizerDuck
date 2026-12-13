using System.ComponentModel;
using System.IO.Packaging;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using static optimizerDuck.Test.UI.StaThread;
using ContextMenu = System.Windows.Controls.ContextMenu;
using EffectThicknessDecorator = Wpf.Ui.Controls.EffectThicknessDecorator;
using ToolTip = System.Windows.Controls.ToolTip;

namespace optimizerDuck.Test.UI;

public sealed class PopupDecoratorTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Retemplating_LiveHostDoesNotRetainOldDecorator(bool tooltip) =>
        RunInStaThreadAsync(async () =>
        {
            Control host = tooltip ? new ToolTip() : new ContextMenu();
            var old = ReplaceTemplate(host);
            var newer = ReplaceTemplate(host);

            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Collect();
            Assert.False(old.IsAlive);
            Assert.False(newer.IsAlive);
            GC.KeepAlive(host);
        });

    [Fact]
    public Task Reparent_PreviousPopupCannotAffectNewTree() =>
        RunInStaThreadAsync(() =>
        {
            var first = new PopupHost();
            var next = new PopupHost();
            var shadow = new DropShadowEffect();
            var element = new Border { Effect = shadow };
            var decorator = Create(element);
            first.Attach(decorator);
            Assert.Equal(decorator.Thickness, first.Panel.Margin);

            first.Panel.Children.Clear();
            next.Attach(decorator);
            Assert.Equal(decorator.Thickness, next.Panel.Margin);
            first.Open();
            Assert.Same(shadow, element.Effect);

            next.Open();
            Assert.Null(element.Effect);
            next.Close();
            Assert.Same(shadow, element.Effect);
            next.Open();
            Assert.Null(element.Effect);
            next.Panel.Children.Clear();
            Assert.Same(shadow, element.Effect);
            next.Open();
            Assert.Same(shadow, element.Effect);
            return Task.CompletedTask;
        });

    [Fact]
    public Task AnimationTargetChange_RestoresOnlyOwnedEffectAndStopsOnUnload() =>
        RunInStaThreadAsync(() =>
        {
            var host = new PopupHost();
            var shadow = new DropShadowEffect();
            var original = new Border { Effect = shadow };
            var decorator = Create(original);
            host.Attach(decorator);
            host.Open();
            Assert.Null(original.Effect);

            var replacement = new Border { Effect = new BlurEffect() };
            decorator.AnimationElement = replacement;
            Assert.Same(shadow, original.Effect);
            host.Close();
            host.Open();
            var newer = new DropShadowEffect();
            replacement.Effect = newer;
            decorator.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            Assert.Same(newer, replacement.Effect);
            host.Open();
            Assert.Same(newer, replacement.Effect);

            decorator.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            host.Open();
            Assert.Null(replacement.Effect);
            host.Close();
            Assert.Same(newer, replacement.Effect);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ComboBoxTemplate_ReopeningRestoresItsShadowAfterTheDelay() =>
        RunInStaThreadAsync(async () =>
        {
            _ = Application.Current;
            _ = PackUriHelper.UriSchemePack;
            var combo = new ComboBox { Items = { "Item" } };
            var window = new Window
            {
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
                Width = 200,
                Height = 100,
                Content = combo,
            };
            try
            {
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                window.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                window.Show();
                combo.ApplyTemplate();
                var popup = Assert.IsType<Popup>(combo.Template.FindName("Popup", combo));
                var decorator = Assert.IsType<EffectThicknessDecorator>(popup.Child);
                decorator.Opacity = 0;
                var target = Assert.IsType<Border>(decorator.Child);
                var shadow = Assert.IsType<DropShadowEffect>(target.Effect);
                var restored = new TaskCompletionSource(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var effect = DependencyPropertyDescriptor.FromProperty(
                    UIElement.EffectProperty,
                    typeof(Border)
                );
                var hidden = false;
                void Changed(object? sender, EventArgs args)
                {
                    if (target.Effect is null)
                        hidden = true;
                    else if (hidden)
                        restored.TrySetResult();
                }

                combo.IsDropDownOpen = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                combo.IsDropDownOpen = false;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(shadow, target.Effect);
                effect.AddValueChanged(target, Changed);
                try
                {
                    combo.IsDropDownOpen = true;
                    await restored.Task.WaitAsync(
                        TimeSpan.FromSeconds(5),
                        TestContext.Current.CancellationToken
                    );
                    Assert.Equal(new Thickness(30, 0, 30, 30), decorator.Margin);
                    Assert.Same(shadow, target.Effect);
                }
                finally
                {
                    effect.RemoveValueChanged(target, Changed);
                }
            }
            finally
            {
                combo.IsDropDownOpen = false;
                window.Close();
            }
        });

    [Fact]
    public Task DetachedChild_LivePopupDoesNotRetainDecorator() =>
        RunInStaThreadAsync(async () =>
        {
            var host = new PopupHost();
            var detached = Detach(host);

            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Collect();
            Assert.False(detached.IsAlive);
            GC.KeepAlive(host);
        });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Detach(PopupHost host)
    {
        var decorator = Create(new Border());
        host.Attach(decorator);
        host.Panel.Children.Clear();
        return new WeakReference(decorator);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReplaceTemplate(Control host)
    {
        var root = new FrameworkElementFactory(typeof(EffectThicknessDecorator));
        root.AppendChild(new FrameworkElementFactory(typeof(Border)));
        host.Template = new ControlTemplate(host.GetType()) { VisualTree = root };
        host.ApplyTemplate();
        var decorator = Assert.IsType<EffectThicknessDecorator>(VisualTreeHelper.GetChild(host, 0));
        Assert.Equal(decorator.Thickness, host.Margin);
        host.Template = new ControlTemplate(host.GetType())
        {
            VisualTree = new FrameworkElementFactory(typeof(Border)),
        };
        host.ApplyTemplate();
        return new WeakReference(decorator);
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static EffectThicknessDecorator Create(Border element) =>
        new()
        {
            Thickness = new Thickness(30, 0, 30, 30),
            AnimationDelay = TimeSpan.FromMinutes(1),
            AnimationElement = element,
            Child = element,
        };

    private sealed class PopupHost : Popup
    {
        public Grid Panel { get; } = new();

        public void Attach(EffectThicknessDecorator decorator)
        {
            Child = Panel;
            var initialize = !decorator.IsInitialized;
            if (initialize)
                decorator.BeginInit();
            Panel.Children.Add(decorator);
            if (initialize)
                decorator.EndInit();
            decorator.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        }

        public void Open() => OnOpened(EventArgs.Empty);

        public void Close() => OnClosed(EventArgs.Empty);
    }
}
