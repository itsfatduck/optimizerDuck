using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace optimizerDuck.UI.Controls;

/// <summary>
/// Builds the first set of cards between input events. By default, wait for every card
/// because a taller item can still change the cell height of a uniform grid.
/// </summary>
internal sealed class InitialCardList : Decorator
{
    public static readonly DependencyProperty IsDataLoadingProperty = DependencyProperty.Register(
        nameof(IsDataLoading),
        typeof(bool),
        typeof(InitialCardList),
        new PropertyMetadata(false, static (d, _) => ((InitialCardList)d).UpdateBuild())
    );

    private readonly Queue<ContentPresenter> _pending = new();
    private DispatcherOperation? _next;
    private bool _ready;

    public InitialCardList()
    {
        Loaded += (_, _) => UpdateBuild();
        Unloaded += (_, _) =>
        {
            _next?.Abort();
            _next = null;
            _pending.Clear();
            Visibility = Visibility.Visible;
        };
    }

    public bool IsDataLoading
    {
        get => (bool)GetValue(IsDataLoadingProperty);
        set => SetValue(IsDataLoadingProperty, value);
    }

    public DataTemplate? CardTemplate { get; set; }

    internal int BatchSize { get; set; } = 1;

    internal bool StageEachLoad { get; set; }

    internal bool RevealStackedRows { get; set; }

    internal void Prepare(ContentPresenter card)
    {
        if (_ready)
        {
            // Keep later filtering and sorting on the normal synchronous layout path.
            Display(card);
            return;
        }

        if (!card.IsLoaded)
        {
            card.Visibility = Visibility.Collapsed;
            card.Loaded += QueueCard;
            return;
        }

        _pending.Enqueue(card);
        UpdateBuild();
    }

    private void QueueCard(object sender, RoutedEventArgs e) => Prepare((ContentPresenter)sender);

    private void Display(ContentPresenter card)
    {
        card.Loaded -= QueueCard;
        if (CardTemplate is not null)
            card.ContentTemplate = CardTemplate;

        card.Visibility = Visibility.Visible;
    }

    private void UpdateBuild()
    {
        var loading = IsDataLoading;
        if (loading && StageEachLoad)
            _ready = false;

        if (loading || _pending.Count > 0 || (StageEachLoad && !_ready))
            Visibility = Visibility.Hidden;

        // A collapsed parent may not generate its first presenters until the next layout pass.
        if (!loading && IsLoaded && Visibility == Visibility.Hidden)
            _next ??= Dispatcher.InvokeAsync(BuildNext, DispatcherPriority.Background);
    }

    private void BuildNext()
    {
        _next = null;
        if (IsDataLoading)
            return;

        var remaining = BatchSize;
        while (_pending.TryDequeue(out var card))
        {
            // A search or category change can remove a container before its turn.
            if (!card.IsLoaded || !IsAncestorOf(card))
                continue;

            // In a vertical stack the next empty slot already has its final top edge.
            // Wait until it is below the viewport, after layout has made room for the scrollbar.
            if (
                RevealStackedRows
                && Visibility == Visibility.Hidden
                && IsArrangeValid
                && ActualHeight > 0
                && card.TranslatePoint(default, this).Y > ActualHeight
            )
                Visibility = Visibility.Visible;

            Display(card);

            if (_pending.Count > 0)
            {
                if (--remaining > 0)
                    continue;

                _next = Dispatcher.InvokeAsync(BuildNext, DispatcherPriority.Background);
                return;
            }

            // A filter can empty the list before any remaining card is built. Clearing
            // that filter is still a first layout, so only finish on a live card.
            _ready = true;
            break;
        }

        // A filter inside the list must keep focus even when a scan found no matches.
        if (StageEachLoad)
            _ready = true;

        Visibility = Visibility.Visible;
    }
}
