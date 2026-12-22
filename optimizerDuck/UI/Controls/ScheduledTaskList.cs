using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace optimizerDuck.UI.Controls;

/// <summary>Supplies unbound row templates to the next virtualizing layout.</summary>
internal sealed class ScheduledTaskList : ItemsControl
{
    private Queue<ContentPresenter>? _rows;

    public ScheduledTaskList() => Unloaded += (_, _) => _rows?.Clear();

    internal ContentPresenter PrepareRow()
    {
        var row = new ContentPresenter { ContentTemplate = ItemTemplate };
        row.ApplyTemplate();
        return row;
    }

    internal void UsePreparedRows(Queue<ContentPresenter> rows)
    {
        // Only fresh presenters are safe here. An automation click can still
        // be queued against a button from the previous inventory.
        _rows = rows;

        // Release leftovers after both the viewport and background cache passes.
        // An older cleanup only touches its own queue.
        Dispatcher.InvokeAsync(rows.Clear, DispatcherPriority.ContextIdle);
    }

    protected override DependencyObject GetContainerForItemOverride() =>
        _rows is not null && _rows.TryDequeue(out var row)
            ? row
            : base.GetContainerForItemOverride();
}
