using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// An <see cref="ObservableCollection{T}"/> whose range operations raise a single
/// <see cref="INotifyCollectionChanged.CollectionChanged"/> event, so a bound list updates once per batch
/// instead of once per item. Keeps view models free of UI-framework collection types.
/// </summary>
internal sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerChanged = new("Item[]");

    /// <summary>Appends <paramref name="items"/> and raises one <see cref="NotifyCollectionChangedAction.Add"/>.</summary>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        var added = items.ToList();
        if (added.Count == 0)
        {
            return;
        }

        var startIndex = Count;
        foreach (var item in added)
        {
            Items.Add(item);
        }

        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (IList)added, startIndex));
    }

    /// <summary>Removes <paramref name="count"/> items from <paramref name="index"/> and raises one
    /// <see cref="NotifyCollectionChangedAction.Remove"/>.</summary>
    public void RemoveRange(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index + count, Count);
        CheckReentrancy();

        if (count == 0)
        {
            return;
        }

        var removed = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            removed.Add(Items[index + i]);
        }

        if (Items is List<T> list)
        {
            list.RemoveRange(index, count);
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                Items.RemoveAt(index);
            }
        }

        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, (IList)removed, index));
    }

    /// <summary>Replaces the whole content and raises one <see cref="NotifyCollectionChangedAction.Reset"/>.</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        var replacement = items.ToList();
        Items.Clear();
        foreach (var item in replacement)
        {
            Items.Add(item);
        }

        RaiseChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private void RaiseChanged(NotifyCollectionChangedEventArgs args)
    {
        OnPropertyChanged(CountChanged);
        OnPropertyChanged(IndexerChanged);
        OnCollectionChanged(args);
    }
}
