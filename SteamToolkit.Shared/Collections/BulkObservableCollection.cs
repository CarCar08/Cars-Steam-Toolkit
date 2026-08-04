using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace SteamToolkit.Shared.Collections;

/// <summary>
/// An <see cref="ObservableCollection{T}"/> that can be refilled with a single change
/// notification.
/// <para>
/// V1 refreshed the games list with <c>Clear()</c> followed by <c>Add()</c> in a loop while a
/// sorted, filtered <c>ICollectionView</c> was attached. Every single <c>Add</c> triggered a
/// re-sort and re-filter pass, giving O(n²) behaviour that got visibly slow on a large library.
/// <see cref="ReplaceAll"/> raises one Reset instead.
/// </para>
/// </summary>
public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    private bool _suppressNotifications;

    public BulkObservableCollection() { }

    public BulkObservableCollection(IEnumerable<T> items) : base(items) { }

    /// <summary>Clears the collection and adds every item, raising exactly one Reset at the end.</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        _suppressNotifications = true;
        try
        {
            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }
        }
        finally
        {
            _suppressNotifications = false;
        }

        RaiseReset();
    }

    /// <summary>Appends many items, raising exactly one Reset at the end.</summary>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var added = false;

        _suppressNotifications = true;
        try
        {
            foreach (var item in items)
            {
                Items.Add(item);
                added = true;
            }
        }
        finally
        {
            _suppressNotifications = false;
        }

        if (added) RaiseReset();
    }

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_suppressNotifications) return;
        base.OnCollectionChanged(e);
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressNotifications) return;
        base.OnPropertyChanged(e);
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
