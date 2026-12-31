using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using optimizerDuck.UI.Controls;
using static optimizerDuck.Test.UI.StaThread;

namespace optimizerDuck.Test.UI;

public sealed class InitialCardListTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DataReady_KeepsListHiddenUntilFirstLayoutFinishes(bool navigateAway) =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = CreateLoadingList(panel);
            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if (navigateAway)
                {
                    window.Content = null;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.Content = list;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }

                Assert.False(list.IsVisible);
                var visibility = new List<bool>();
                list.IsVisibleChanged += (_, e) => visibility.Add((bool)e.NewValue);

                list.IsDataLoading = false;
                var first = AddCard(list, panel);
                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.Empty(visibility);
                Assert.Null(first.ContentTemplate);

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal([true], visibility);
                Assert.Same(list.CardTemplate, first.ContentTemplate);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task EmptyResult_ReleasesLoadingAndStillStagesTheFirstMatchingCard() =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = CreateLoadingList(panel);
            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                list.IsDataLoading = false;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(list.IsVisible);

                var first = AddCard(list, panel);
                Assert.Null(first.ContentTemplate);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(list.CardTemplate, first.ContentTemplate);
                Assert.True(first.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task FirstLayout_YieldsToInputAndResumesAfterReattachment() =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = new InitialCardList { CardTemplate = new DataTemplate(), Child = panel };
            var first = AddCard(list, panel);
            var second = AddCard(list, panel);
            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.Equal(Visibility.Hidden, list.Visibility);
                Assert.Null(first.ContentTemplate);

                // One card runs before this continuation, the next waits behind it.
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Same(list.CardTemplate, first.ContentTemplate);
                Assert.Null(second.ContentTemplate);

                window.Content = null;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Null(second.ContentTemplate);

                window.Content = list;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Same(list.CardTemplate, second.ContentTemplate);
                Assert.True(first.IsVisible);
                Assert.True(second.IsVisible);

                var filtered = AddCard(list, panel);
                Assert.Same(list.CardTemplate, filtered.ContentTemplate);
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FirstLayout_OnlyRevealsAnOptedInStackAfterItFillsTheViewport(bool reveal) =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = new InitialCardList
            {
                CardTemplate = new DataTemplate(),
                Child = new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                RevealStackedRows = reveal,
            };

            // Each data template has a slot in the stack even while its content is collapsed.
            var rows = new List<ContentPresenter>();
            foreach (var height in new[] { 110, 110, 110, 360 })
            {
                var row = new ContentPresenter { Height = height };
                list.Prepare(row);
                panel.Children.Add(new Border { Child = row });
                rows.Add(row);
            }

            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Input);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.False(list.IsVisible);

                await Dispatcher.Yield(DispatcherPriority.Background);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Equal(reveal, list.IsVisible);
                Assert.NotNull(rows[2].ContentTemplate);
                Assert.Null(rows[3].ContentTemplate);
                var position = rows[1].TranslatePoint(new Point(10, 10), list);

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(list.IsVisible);
                Assert.NotNull(rows[3].ContentTemplate);
                Assert.Equal(position, rows[1].TranslatePoint(new Point(10, 10), list));
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FilterDuringFirstLayout_SkipsRemovedContainersAndStagesTheReplacement(
        bool clearedFirst
    ) =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = new InitialCardList { CardTemplate = new DataTemplate(), Child = panel };
            var removed = AddCard(list, panel);
            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Input);
                panel.Children.Clear();
                if (clearedFirst)
                {
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.True(list.IsVisible);
                }

                var replacement = AddCard(list, panel);
                Assert.Null(replacement.ContentTemplate);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                Assert.Null(removed.ContentTemplate);
                Assert.Same(list.CardTemplate, replacement.ContentTemplate);
                Assert.True(replacement.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Refresh_StagesTheNewInventoryButKeepsFilteringImmediate() =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = CreateLoadingList(panel);
            list.StageEachLoad = true;
            var window = Show(list);
            try
            {
                list.IsDataLoading = false;
                var initial = AddCard(list, panel);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(initial.IsVisible);

                list.IsDataLoading = true;
                panel.Children.Clear();
                var first = AddCard(list, panel);
                var last = AddCard(list, panel);
                list.IsDataLoading = false;

                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.Null(first.ContentTemplate);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Same(list.CardTemplate, first.ContentTemplate);
                Assert.Null(last.ContentTemplate);
                Assert.False(list.IsVisible);

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(last.IsVisible);
                Assert.Same(list.CardTemplate, AddCard(list, panel).ContentTemplate);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task LoadedRows_KeepTheirOwnTemplatesAndRevealOnlyAfterTheLastBatch() =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = new InitialCardList { BatchSize = 2, Child = panel };
            var template = new DataTemplate();
            var rows = new List<ContentPresenter>();
            for (var i = 0; i < 3; i++)
            {
                var row = new ContentPresenter
                {
                    ContentTemplate = template,
                    Visibility = Visibility.Collapsed,
                };
                row.Loaded += (_, _) => list.Prepare(row);
                panel.Children.Add(row);
                rows.Add(row);
            }

            var window = Show(list);
            try
            {
                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.False(list.IsVisible);
                await Dispatcher.Yield(DispatcherPriority.Background);
                Assert.Equal(2, rows.Count(row => row.Visibility == Visibility.Visible));
                Assert.False(list.IsVisible);

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.All(rows, row =>
                {
                    Assert.True(row.IsVisible);
                    Assert.Same(template, row.ContentTemplate);
                });
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyScan_LeavesTheToolbarVisibleWhenAFilterRevealsMatches(bool finishAway) =>
        RunInStaThreadAsync(async () =>
        {
            var panel = new StackPanel();
            var list = CreateLoadingList(panel);
            list.StageEachLoad = true;
            var window = Show(list);
            try
            {
                if (finishAway)
                {
                    window.Content = null;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Assert.False(list.IsLoaded);
                }

                list.IsDataLoading = false;
                if (finishAway)
                    window.Content = list;

                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var match = AddCard(list, panel);
                Assert.Same(list.CardTemplate, match.ContentTemplate);
                Assert.True(list.IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

    private static InitialCardList CreateLoadingList(StackPanel panel) =>
        new()
        {
            CardTemplate = new DataTemplate(),
            Child = panel,
            IsDataLoading = true,
        };

    private static ContentPresenter AddCard(InitialCardList list, StackPanel panel)
    {
        var card = new ContentPresenter();
        list.Prepare(card);
        panel.Children.Add(card);
        return card;
    }

    private static Window Show(InitialCardList list)
    {
        var window = new Window
        {
            Content = list,
            Width = 300,
            Height = 200,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Opacity = 0,
        };
        window.Show();
        return window;
    }
}
