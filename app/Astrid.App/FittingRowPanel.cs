using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Astrid.App;

/// <summary>
/// One row of items of different widths. When the row is too wide the widest items narrow first,
/// down to a floor. Below the floor the items split into even rows (task ac748cb1).
/// </summary>
/// <remarks>
/// <para>
/// For a short choice of labelled pills, such as the detail pane's board states. They read as one
/// row, as the Mac draws them. <see cref="ChipWrapPanel"/> wrapped them wherever the room ran out,
/// which in the board callout left "Ready" and "Doing" on a second line cut off by the comment bar.
/// </para>
/// <para>
/// Each item keeps its natural width if it is no wider than a shared cap, and the cap is set so the
/// row exactly fills the room. So "Ready" stays whole while "Ideas/Inbox" trims, rather than every
/// label losing the same share. An item that trims must say so itself, with <c>TextTrimming</c>.
/// </para>
/// <para>
/// The cap never goes under <see cref="MinItemWidth"/>. Four pills at 37 pixels read as "W… I… R…
/// D…", which is no choice at all, so when one row cannot keep every item that wide the items
/// split into as few rows as can, the same number on each (two and two, not three and one).
/// </para>
/// <para>
/// <see cref="ShrinkingRowPanel"/> is the same idea for items that are all the same width. Layout
/// only, like both of those: no business logic belongs in <c>app/</c>.
/// </para>
/// </remarks>
public sealed partial class FittingRowPanel : Panel
{
    /// <summary>The gap between items, across and down.</summary>
    public double Spacing { get; set; } = 4;

    /// <summary>The narrowest an item is made before the row breaks.</summary>
    public double MinItemWidth { get; set; } = 56;

    private double[] _natural = [];

    /// <summary>Each item's row and width, out of <paramref name="available"/>.</summary>
    private (int Row, double Width)[] Layout(double available)
    {
        var count = _natural.Length;
        for (var rows = 1; rows < count; rows++)
        {
            var layout = InRows(rows, available);
            if (layout is not null)
            {
                return layout;
            }
        }
        // One to a row, each as wide as it may be.
        return Enumerable.Range(0, count)
            .Select(index => (index, double.IsInfinity(available) ? _natural[index] : Math.Min(_natural[index], available)))
            .ToArray();
    }

    /// <summary>The items in <paramref name="rows"/> even rows, or null if one goes under the floor.</summary>
    private (int Row, double Width)[]? InRows(int rows, double available)
    {
        var count = _natural.Length;
        var perRow = (int)Math.Ceiling(count / (double)rows);
        var layout = new (int Row, double Width)[count];
        for (var row = 0; row * perRow < count; row++)
        {
            var first = row * perRow;
            var widths = Fit(first, Math.Min(perRow, count - first), available);
            for (var offset = 0; offset < widths.Length; offset++)
            {
                if (widths[offset] < Math.Min(MinItemWidth, _natural[first + offset]))
                {
                    return null;
                }
                layout[first + offset] = (row, widths[offset]);
            }
        }
        return layout;
    }

    /// <summary>
    /// The widths of <paramref name="count"/> items from <paramref name="first"/> in one row: their
    /// natural widths, with the widest capped so the row fills <paramref name="available"/>.
    /// </summary>
    private double[] Fit(int first, int count, double available)
    {
        var widths = _natural[first..(first + count)];
        var room = available - (Spacing * Math.Max(0, count - 1));
        if (double.IsInfinity(available) || widths.Sum() <= room)
        {
            return widths;
        }

        // The narrowest items keep their width while the room left can still give every wider one
        // at least as much; the first that cannot sets the cap for it and every item after it.
        var order = Enumerable.Range(0, count).OrderBy(index => widths[index]).ToArray();
        var capped = (double[])widths.Clone();
        var left = Math.Max(0, room);
        for (var position = 0; position < count; position++)
        {
            var share = left / (count - position);
            if (widths[order[position]] > share)
            {
                foreach (var index in order[position..])
                {
                    capped[index] = share;
                }
                break;
            }
            left -= widths[order[position]];
        }
        return capped;
    }

    protected override Size MeasureOverride(Size available)
    {
        var children = Children.ToList();
        _natural = new double[children.Count];
        for (var index = 0; index < children.Count; index++)
        {
            children[index].Measure(new Size(double.PositiveInfinity, available.Height));
            _natural[index] = children[index].DesiredSize.Width;
        }
        if (children.Count == 0)
        {
            return new Size(0, 0);
        }

        var layout = Layout(available.Width);
        var rows = layout.Max(item => item.Row) + 1;
        var rowWidths = new double[rows];
        var rowHeights = new double[rows];
        for (var index = 0; index < children.Count; index++)
        {
            var (row, width) = layout[index];
            children[index].Measure(new Size(width, double.PositiveInfinity));
            rowWidths[row] += width + (rowWidths[row] > 0 ? Spacing : 0);
            rowHeights[row] = Math.Max(rowHeights[row], children[index].DesiredSize.Height);
        }
        return new Size(rowWidths.Max(), rowHeights.Sum() + (Spacing * (rows - 1)));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var children = Children.ToList();
        if (children.Count == 0 || children.Count != _natural.Length)
        {
            return final;
        }
        var layout = Layout(final.Width);
        var rows = layout.Max(item => item.Row) + 1;
        var rowHeights = new double[rows];
        for (var index = 0; index < children.Count; index++)
        {
            rowHeights[layout[index].Row] = Math.Max(rowHeights[layout[index].Row], children[index].DesiredSize.Height);
        }

        double x = 0, y = 0;
        var current = 0;
        for (var index = 0; index < children.Count; index++)
        {
            var (row, width) = layout[index];
            if (row != current)
            {
                y += rowHeights[current] + Spacing;
                x = 0;
                current = row;
            }
            children[index].Arrange(new Rect(x, y, width, rowHeights[row]));
            x += width + Spacing;
        }
        return final;
    }
}
