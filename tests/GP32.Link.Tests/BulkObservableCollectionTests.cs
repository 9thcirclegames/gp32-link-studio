using System.Collections.Specialized;
using System.ComponentModel;
using GP32.Link.Core.Ui;
using Xunit;

namespace GP32.Link.Tests;

public sealed class BulkObservableCollectionTests
{
    [Fact]
    public void ReplaceAll_RaisesOneResetAndCountAndIndexerNotifications()
    {
        var collection = new BulkObservableCollection<int> { 1, 2 };
        var properties = new List<string?>();
        var changes = new List<NotifyCollectionChangedEventArgs>();
        ((INotifyPropertyChanged)collection).PropertyChanged += (_, e) => properties.Add(e.PropertyName);
        collection.CollectionChanged += (_, e) => changes.Add(e);

        collection.ReplaceAll(new[] { 3, 4, 5 });

        Assert.Equal(new[] { 3, 4, 5 }, collection);
        Assert.Equal(new[] { "Count", "Item[]" }, properties);
        var change = Assert.Single(changes);
        Assert.Equal(NotifyCollectionChangedAction.Reset, change.Action);
    }

    [Fact]
    public void ReplaceAll_EmptyListStillRaisesOneReset()
    {
        var collection = new BulkObservableCollection<int> { 1 };
        var changes = 0;
        collection.CollectionChanged += (_, e) =>
        {
            Assert.Equal(NotifyCollectionChangedAction.Reset, e.Action);
            changes++;
        };

        collection.ReplaceAll(Array.Empty<int>());

        Assert.Empty(collection);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ReplaceAll_NullThrowsArgumentNullException()
    {
        var collection = new BulkObservableCollection<int>();

        Assert.Throws<ArgumentNullException>(() => collection.ReplaceAll(null!));
    }

    [Fact]
    public void ReplaceAll_CollectionItselfCopiesBeforeReplacing()
    {
        var collection = new BulkObservableCollection<int> { 1, 2, 3 };

        collection.ReplaceAll(collection);

        Assert.Equal(new[] { 1, 2, 3 }, collection);
    }
}
