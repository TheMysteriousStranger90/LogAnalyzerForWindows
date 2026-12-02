using System.Collections.Specialized;
using LogAnalyzerForWindows.ViewModels;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class RangeObservableCollectionTests
{
    private static (RangeObservableCollection<int> Collection, List<NotifyCollectionChangedEventArgs> Events) Create(
        params int[] items)
    {
        var collection = new RangeObservableCollection<int>();
        foreach (var item in items)
        {
            collection.Add(item);
        }

        var events = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => events.Add(e);
        return (collection, events);
    }

    [Fact]
    public void AddRange_SeveralItems_AppendsThemWithOneAddEvent()
    {
        // Arrange
        var (collection, events) = Create(1, 2);

        // Act
        collection.AddRange([3, 4, 5]);

        // Assert
        Assert.Equal([1, 2, 3, 4, 5], collection);
        var e = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, e.Action);
        Assert.Equal(2, e.NewStartingIndex);
        Assert.Equal([3, 4, 5], e.NewItems!.Cast<int>());
    }

    [Fact]
    public void AddRange_NoItems_RaisesNoEvent()
    {
        // Arrange
        var (collection, events) = Create(1);

        // Act
        collection.AddRange([]);

        // Assert
        Assert.Equal([1], collection);
        Assert.Empty(events);
    }

    [Fact]
    public void RemoveRange_FromTheStart_RemovesThemWithOneRemoveEvent()
    {
        // Arrange
        var (collection, events) = Create(1, 2, 3, 4);

        // Act
        collection.RemoveRange(0, 3);

        // Assert
        Assert.Equal([4], collection);
        var e = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Remove, e.Action);
        Assert.Equal(0, e.OldStartingIndex);
        Assert.Equal([1, 2, 3], e.OldItems!.Cast<int>());
    }

    [Fact]
    public void RemoveRange_PastTheEnd_Throws()
    {
        // Arrange
        var (collection, _) = Create(1, 2);

        // Act and Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => collection.RemoveRange(1, 2));
    }

    [Fact]
    public void ReplaceAll_NewItems_ReplacesContentWithOneResetEvent()
    {
        // Arrange
        var (collection, events) = Create(1, 2, 3);

        // Act
        collection.ReplaceAll([7, 8]);

        // Assert
        Assert.Equal([7, 8], collection);
        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(events).Action);
    }
}
