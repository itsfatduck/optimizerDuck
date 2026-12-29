using System.Windows;
using System.Windows.Controls;

namespace optimizerDuck.UI.Controls;

internal sealed class ToolbarPanel : Panel
{
    private const double RowGap = 8;
    private const double WidthTolerance = 1e-6;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            var constraint = availableSize;
            // Typing a long query shouldn't move the filters to another row.
            if (child is TextBox search)
                constraint.Width = search.MinWidth + search.Margin.Left + search.Margin.Right;

            child.Measure(constraint);
        }

        return LayoutRows(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutRows(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size LayoutRows(double width, bool arrange)
    {
        var children = InternalChildren;
        double top = 0;
        double widest = 0;
        int start = 0;
        while (start < children.Count)
        {
            double rowWidth = 0;
            double rowHeight = 0;
            int end = start;
            while (end < children.Count)
            {
                var size = children[end].DesiredSize;
                if (end > start && rowWidth + size.Width > width + WidthTolerance)
                    break;

                rowWidth += size.Width;
                rowHeight = Math.Max(rowHeight, size.Height);
                end++;
            }

            if (start > 0)
                top += RowGap;

            if (arrange)
            {
                double x = 0;
                for (int i = start; i < end; i++)
                {
                    var child = children[i];
                    double slot = child.DesiredSize.Width;
                    if (i == start && child is TextBox search)
                        slot += Math.Max(
                            0,
                            Math.Min(width - rowWidth, search.MaxWidth - search.MinWidth)
                        );
                    else if (i == end - 1 && child is Panel)
                        slot = Math.Max(slot, width - x);

                    child.Arrange(new Rect(x, top, slot, rowHeight));
                    x += slot;
                }
            }

            top += rowHeight;
            widest = Math.Max(widest, rowWidth);
            start = end;
        }

        return new Size(widest, top);
    }
}
