using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace KagiMio.Desktop.Models;

/// <summary>
/// ObservableCollection with a single-notification ReplaceAll operation so switching
/// large categories (e.g. 500+ Trash items) does not fire hundreds of layout passes.
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        CheckReentrancy();
        Items.Clear();

        if (Items is List<T> backingList)
        {
            backingList.AddRange(items);
        }
        else
        {
            foreach (T item in items)
            {
                Items.Add(item);
            }
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
