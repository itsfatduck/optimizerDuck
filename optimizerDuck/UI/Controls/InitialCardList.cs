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

    internal bool RevealStackedRows { get; set; }

    internal void Prepare(ContentPresenter card)
    {
        if (_ready)
        {
            // Keep later filtering and sorting on the normal synchronous layout path.
            card.ContentTemplate = CardTemplate;
            return;
        }

        card.Visibility = Visibility.Collapsed;
        card.Loaded += QueueCard;
    }

    private void QueueCard(object sender, RoutedEventArgs e)
    {
        _pending.Enqueue((ContentPresenter)sender);
        UpdateBuild();
    }

    private void UpdateBuild()
    {
        var loading = IsDataLoading;
        if (loading || _pending.Count > 0)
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

            card.Loaded -= QueueCard;
            card.ContentTemplate = CardTemplate;
            card.Visibility = Visibility.Visible;

            if (_pending.Count > 0)
            {
                _next = Dispatcher.InvokeAsync(BuildNext, DispatcherPriority.Background);
                return;
            }

            // A filter can empty the list before any remaining card is built. Clearing
            // that filter is still a first layout, so only finish on a live card.
            _ready = true;
            break;
        }

        Visibility = Visibility.Visible;
    }
}
