using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private bool _inventoryPageDirty = true, _plannerPageDirty = true, _guidePageDirty = true, _masteryPageDirty = true;
    private DispatcherOperation? _inventoryPageRefresh;
    private ResurgenceRotation? _lastInventoryRotation;
    private readonly Dictionary<ItemsControl, DependencyPropertyChangedEventHandler> _progressiveResumeHandlers = new();

    private void InvalidateMasteryPage()
    {
        _cachedFavMasteryXp = null;
        _masteryPageDirty = true;
        if (Page0.IsVisible) RefreshMasteryCardsInternal();
    }

    private void InvalidateInventoryPage()
    {
        _inventoryPageDirty = true;
        if (Page1.IsVisible) QueueInventoryPageRefresh();
    }

    private void InvalidatePlannerPage()
    {
        _plannerPageDirty = true;
        if (Page13.IsVisible) QueueInventoryPageRefresh();
    }

    private void InvalidateGuidePage()
    {
        _guidePageDirty = true;
        if (Page8.IsVisible) QueueInventoryPageRefresh();
    }

    private void RefreshRelicRotationPages()
    {
        var rotation = _worldState.Resurgence is { } current && current.ExpiryUtc > DateTime.UtcNow ? current : null;
        if (_lastInventoryRotation?.ExpiryUtc == rotation?.ExpiryUtc &&
            (_lastInventoryRotation == null || rotation == null || _lastInventoryRotation.Offers.SequenceEqual(rotation.Offers))) return;
        _lastInventoryRotation = rotation;
        InvalidatePlannerPage();
        if (_showResurgence) InvalidateGuidePage();
    }

    private void QueueInventoryPageRefresh()
    {
        if (_inventoryPageRefresh?.Status == DispatcherOperationStatus.Pending) return;
        _inventoryPageRefresh = Dispatcher.InvokeAsync(() =>
        {
            if (Page0.IsVisible && _masteryPageDirty) RefreshMasteryCardsInternal();
            if (Page1.IsVisible && _inventoryPageDirty) RenderInventoryCards();
            if (Page13.IsVisible && _plannerPageDirty) RefreshPlanner();
            if (Page8.IsVisible && _guidePageDirty) RefreshRelicsList();
        }, DispatcherPriority.Background);
    }

    private void SetProgressiveCards<T>(ItemsControl control, IEnumerable<T> cards, int batchSize)
    {
        if (_progressiveResumeHandlers.Remove(control, out var oldResume))
            control.IsVisibleChanged -= oldResume;

        // Build each group of card view models when the dispatcher can present it.
        var source = cards.GetEnumerator();
        var items = new ObservableCollection<T>();
        control.ItemsSource = items;
        DependencyPropertyChangedEventHandler? resumeHandler = null;
        resumeHandler = (sender, e) =>
        {
            if (!control.IsVisible) return;
            control.IsVisibleChanged -= resumeHandler;
            if (_progressiveResumeHandlers.TryGetValue(control, out var current) && ReferenceEquals(current, resumeHandler))
                _progressiveResumeHandlers.Remove(control);
            Dispatcher.InvokeAsync(Append, DispatcherPriority.Background);
        };
        Append();

        void Append()
        {
            if (!ReferenceEquals(control.ItemsSource, items))
            {
                source.Dispose();
                return;
            }
            if (!control.IsVisible)
            {
                _progressiveResumeHandlers[control] = resumeHandler!;
                control.IsVisibleChanged += resumeHandler;
                return;
            }

            for (int i = 0; i < batchSize; i++)
            {
                if (!source.MoveNext())
                {
                    source.Dispose();
                    return;
                }
                items.Add(source.Current);
            }
            Dispatcher.InvokeAsync(Append, DispatcherPriority.Background);
        }
    }
}
