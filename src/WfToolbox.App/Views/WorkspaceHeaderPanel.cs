using System.Windows;

namespace WfToolbox.App.Views;

// 左侧标题和页签保持一组，宽度不足时将右侧操作整体移到下一行。
public sealed class WorkspaceHeaderPanel : System.Windows.Controls.Panel
{
    private const double Gap = 8;

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
    {
        foreach (UIElement child in InternalChildren) child.Measure(availableSize);
        var left = InternalChildren[0].DesiredSize;
        var right = InternalChildren[1].DesiredSize;
        double width = left.Width + (right.Width > 0 ? Gap + right.Width : 0);
        return width > availableSize.Width
            ? new(Math.Max(left.Width, right.Width), left.Height + Gap + right.Height)
            : new(width, Math.Max(left.Height, right.Height));
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
    {
        var left = InternalChildren[0];
        var right = InternalChildren[1];
        var a = left.DesiredSize;
        var b = right.DesiredSize;
        bool wrap = b.Width > 0 && a.Width + Gap + b.Width > finalSize.Width;
        left.Arrange(new Rect(0, wrap ? 0 : (finalSize.Height - a.Height) / 2, a.Width, a.Height));
        right.Arrange(new Rect(finalSize.Width - b.Width, wrap ? a.Height + Gap : (finalSize.Height - b.Height) / 2, b.Width, b.Height));
        return finalSize;
    }
}
