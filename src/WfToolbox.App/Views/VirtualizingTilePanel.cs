using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WfToolbox.App.Views;

/// <summary>
/// 高性能虚拟化多列等宽网格面板（支持 2 列 / 3 列动态自适应与 UI 容器回收）。
/// 彻底替代外层 ScrollViewer + UniformGrid 的全量 VisualTree 实例化，实现数百/数千张库存与精通卡片毫秒级切换与丝滑滚动。
/// </summary>
public sealed class VirtualizingTilePanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(VirtualizingTilePanel),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty AutoTwoColumnsBelowWidthProperty = DependencyProperty.Register(
        nameof(AutoTwoColumnsBelowWidth), typeof(double), typeof(VirtualizingTilePanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    public static readonly DependencyProperty EstimatedRowHeightProperty = DependencyProperty.Register(
        nameof(EstimatedRowHeight), typeof(double), typeof(VirtualizingTilePanel),
        new FrameworkPropertyMetadata(148.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public int Columns
    {
        get => Math.Max(1, (int)GetValue(ColumnsProperty));
        set => SetValue(ColumnsProperty, Math.Max(1, value));
    }

    public double AutoTwoColumnsBelowWidth
    {
        get => (double)GetValue(AutoTwoColumnsBelowWidthProperty);
        set => SetValue(AutoTwoColumnsBelowWidthProperty, value);
    }

    public double EstimatedRowHeight
    {
        get => (double)GetValue(EstimatedRowHeightProperty);
        set => SetValue(EstimatedRowHeightProperty, value);
    }

    private readonly Dictionary<int, double> _measuredRowHeights = new();
    private Size _extent;
    private Size _viewport;
    private Point _offset;
    private int _lastEffectiveCols = 3;
    private double _lastViewportWidth;

    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => _offset.X;
    public double VerticalOffset => _offset.Y;
    public ScrollViewer? ScrollOwner { get; set; }

    private int ResolveEffectiveColumns(double availableWidth)
    {
        int cols = Math.Max(1, Columns);
        double threshold = AutoTwoColumnsBelowWidth;
        if (threshold > 0 && cols > 2 && availableWidth > 0 && !double.IsInfinity(availableWidth) && availableWidth < threshold)
            return 2;
        return cols;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        _measuredRowHeights.Clear();
        if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
        {
            _offset.Y = 0;
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    private double GetRowHeight(int row) =>
        _measuredRowHeights.TryGetValue(row, out double h) ? h : Math.Max(48.0, EstimatedRowHeight);

    private double GetRowTop(int targetRow)
    {
        double y = 0;
        for (int r = 0; r < targetRow; r++)
            y += GetRowHeight(r);
        return y;
    }

    private double ComputeTotalHeight(int totalRows)
    {
        double h = 0;
        for (int r = 0; r < totalRows; r++)
            h += GetRowHeight(r);
        return h;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var itemsControl = ItemsControl.GetItemsOwner(this);
        int itemCount = itemsControl?.HasItems == true ? itemsControl.Items.Count : 0;

        bool boundedViewport = !double.IsInfinity(availableSize.Height) && ScrollOwner != null;
        double width = double.IsInfinity(availableSize.Width) ? Math.Max(320, _viewport.Width) : availableSize.Width;
        int cols = ResolveEffectiveColumns(width);

        if (cols != _lastEffectiveCols || Math.Abs(width - _lastViewportWidth) > 1.5)
        {
            _measuredRowHeights.Clear();
            _lastEffectiveCols = cols;
            _lastViewportWidth = width;
        }

        int totalRows = itemCount == 0 ? 0 : (itemCount + cols - 1) / cols;
        double cellWidth = Math.Max(40, width / cols);

        if (itemCount == 0)
        {
            CleanUpItems(0, -1);
            UpdateScrollInfo(new Size(width, boundedViewport ? availableSize.Height : 0), new Size(width, 0));
            return new Size(width, boundedViewport ? availableSize.Height : 0);
        }

        int firstRow = 0;
        int lastRow = totalRows - 1;

        if (boundedViewport)
        {
            // 根据当前滚动偏移定位可见起止行（上下各多预热 1 行缓冲防闪烁）
            double prelimExtent = ComputeTotalHeight(totalRows);
            if (_offset.Y + availableSize.Height > prelimExtent)
                _offset.Y = Math.Max(0, prelimExtent - availableSize.Height);

            double accum = 0;
            firstRow = 0;
            for (int r = 0; r < totalRows; r++)
            {
                double rh = GetRowHeight(r);
                if (accum + rh >= _offset.Y)
                {
                    firstRow = Math.Max(0, r - 1);
                    break;
                }
                accum += rh;
                firstRow = r;
            }

            double bottomTarget = _offset.Y + availableSize.Height;
            accum = GetRowTop(firstRow);
            lastRow = firstRow;
            for (int r = firstRow; r < totalRows; r++)
            {
                lastRow = r;
                accum += GetRowHeight(r);
                if (accum >= bottomTarget)
                {
                    lastRow = Math.Min(totalRows - 1, r + 1);
                    break;
                }
            }
        }

        int firstItemIndex = firstRow * cols;
        int lastItemIndex = Math.Min(itemCount - 1, (lastRow + 1) * cols - 1);

        // WPF 规定：在首次访问 ItemContainerGenerator 之前必须先访问 InternalChildren，否则 Generator 为 null！
        var children = InternalChildren;
        if (ItemContainerGenerator is not { } generator)
        {
            double fallbackHeight = ComputeTotalHeight(totalRows);
            Size fallbackViewport = new(width, boundedViewport ? availableSize.Height : fallbackHeight);
            UpdateScrollInfo(fallbackViewport, new Size(width, fallbackHeight));
            return fallbackViewport;
        }

        // 先回收/移除超出可视范围的旧容器，确保 InternalChildren 与 Generator 索引严格升序对齐，
        // 避免大幅向下滚动时新容器被插到旧容器前面导致 CleanUpItems 误删当前可视项。
        CleanUpItems(firstItemIndex, lastItemIndex);

        GeneratorPosition startPos = generator.GeneratorPositionFromIndex(firstItemIndex);
        int childIndex = startPos.Offset == 0 ? startPos.Index : startPos.Index + 1;

        using (generator.StartAt(startPos, GeneratorDirection.Forward, true))
        {
            for (int itemIdx = firstItemIndex; itemIdx <= lastItemIndex; itemIdx++, childIndex++)
            {
                if (generator.GenerateNext(out bool newlyRealized) is not UIElement child) continue;
                int existingIdx = children.IndexOf(child);
                if (existingIdx < 0)
                {
                    if (childIndex >= children.Count)
                        AddInternalChild(child);
                    else
                        InsertInternalChild(childIndex, child);
                    generator.PrepareItemContainer(child);
                }
                else
                {
                    if (existingIdx != childIndex)
                    {
                        RemoveInternalChildRange(existingIdx, 1);
                        int targetIdx = Math.Clamp(childIndex, 0, children.Count);
                        if (targetIdx >= children.Count)
                            AddInternalChild(child);
                        else
                            InsertInternalChild(targetIdx, child);
                    }
                    if (newlyRealized)
                        generator.PrepareItemContainer(child);
                }

                child.Measure(new Size(cellWidth, double.PositiveInfinity));
            }
        }

        // 统计已实现行的精确最大高度
        for (int r = firstRow; r <= lastRow; r++)
        {
            double maxH = 0;
            for (int c = 0; c < cols; c++)
            {
                int idx = r * cols + c;
                if (idx > lastItemIndex) break;
                var pos = generator.GeneratorPositionFromIndex(idx);
                if (pos.Offset == 0 && pos.Index >= 0 && pos.Index < InternalChildren.Count)
                    maxH = Math.Max(maxH, InternalChildren[pos.Index].DesiredSize.Height);
            }
            if (maxH > 0)
                _measuredRowHeights[r] = maxH;
        }

        double totalHeight = ComputeTotalHeight(totalRows);
        Size viewport = new(width, boundedViewport ? availableSize.Height : totalHeight);
        Size extent = new(width, totalHeight);
        UpdateScrollInfo(viewport, extent);

        return new Size(width, boundedViewport ? availableSize.Height : totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var itemsControl = ItemsControl.GetItemsOwner(this);
        int itemCount = itemsControl?.HasItems == true ? itemsControl.Items.Count : 0;
        var children = InternalChildren;
        if (itemCount == 0 || children.Count == 0 || ItemContainerGenerator is not { } generator)
            return finalSize;

        int cols = ResolveEffectiveColumns(finalSize.Width);
        double cellWidth = Math.Max(40, finalSize.Width / cols);
        bool scrolled = ScrollOwner != null;
        double yShift = scrolled ? _offset.Y : 0;

        for (int i = 0; i < children.Count; i++)
        {
            UIElement child = children[i];
            int itemIndex = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (itemIndex < 0 || itemIndex >= itemCount) continue;

            int row = itemIndex / cols;
            int col = itemIndex % cols;
            double top = GetRowTop(row) - yShift;
            double rowHeight = GetRowHeight(row);
            child.Arrange(new Rect(col * cellWidth, top, cellWidth, rowHeight));
        }

        return finalSize;
    }

    private void CleanUpItems(int minDesiredGenerated, int maxDesiredGenerated)
    {
        var children = InternalChildren;
        if (children.Count == 0 || ItemContainerGenerator is not { } generator) return;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var childGeneratorPos = new GeneratorPosition(i, 0);
            int itemIndex = generator.IndexFromGeneratorPosition(childGeneratorPos);
            if (itemIndex < minDesiredGenerated || itemIndex > maxDesiredGenerated)
            {
                generator.Remove(childGeneratorPos, 1);
                RemoveInternalChildRange(i, 1);
            }
        }
    }

    private void UpdateScrollInfo(Size viewport, Size extent)
    {
        bool changed = viewport != _viewport || extent != _extent;
        _viewport = viewport;
        _extent = extent;

        if (_offset.Y + _viewport.Height > _extent.Height)
        {
            double clamped = Math.Max(0, _extent.Height - _viewport.Height);
            if (Math.Abs(clamped - _offset.Y) > 0.5)
            {
                _offset.Y = clamped;
                changed = true;
            }
        }

        if (changed)
            ScrollOwner?.InvalidateScrollInfo();
    }

    private const double ScrollLineDelta = 48.0;
    private const double MouseWheelDelta = 112.0;

    public void LineUp() => SetVerticalOffset(_offset.Y - ScrollLineDelta);
    public void LineDown() => SetVerticalOffset(_offset.Y + ScrollLineDelta);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageUp() => SetVerticalOffset(_offset.Y - _viewport.Height * 0.9);
    public void PageDown() => SetVerticalOffset(_offset.Y + _viewport.Height * 0.9);
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelUp() => SetVerticalOffset(_offset.Y - MouseWheelDelta);
    public void MouseWheelDown() => SetVerticalOffset(_offset.Y + MouseWheelDelta);
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        double maxOffset = Math.Max(0, _extent.Height - _viewport.Height);
        double clamped = Math.Clamp(offset, 0, maxOffset);
        if (Math.Abs(clamped - _offset.Y) < 0.5) return;
        _offset.Y = clamped;
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle) => rectangle;
}
