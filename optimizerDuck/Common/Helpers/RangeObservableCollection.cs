using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace optimizerDuck.Common.Helpers;

/// <summary>
///     An <see cref="ObservableCollection{T}" /> supporting atomic batch replacement with a single
///     <see cref="NotifyCollectionChangedAction.Reset" /> notification instead of per-item events.
/// </summary>
public class RangeObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>
    ///     Replaces all elements in the collection with <paramref name="items" /> while raising a single reset notification.
    /// </summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        CheckReentrancy();
        Items.Clear();
        foreach (var item in items)
            Items.Add(item);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(
            new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset)
        );
    }
}
