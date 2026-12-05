using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Astrid.App;

/// <summary>
/// One row of equal items, each as wide as <see cref="MaxItemWidth"/> or its share of the room,
/// whichever is less (task e012526e).
/// </summary>
/// <remarks>
/// <para>
/// For a choice of a few equal squares, such as the detail pane's four priorities. They read as
/// one row, so when the room runs out they give up width rather than wrapping. On the board the
/// pane is only as wide as the room beside the card, and <see cref="ChipWrapPanel"/> used to drop
/// "!!!" onto a second line there.
/// </para>
/// <para>
/// Layout only, like <see cref="ChipWrapPanel"/>: no business logic belongs in <c>app/</c>.
/// </para>
/// </remarks>
public sealed partial class ShrinkingRowPanel : Panel
{
    /// <summary>The gap between items.</summary>
    public double Spacing { get; set; } = 8;

    /// <summary>The width each item takes when there is room for it.</summary>
    public double MaxItemWidth { get; set; } = 36;

    private double ItemWidth(double available, int count)
    {
        if (count == 0)
        {
            return 0;
        }
        var share = (available - (Spacing * (count - 1))) / count;
        return double.IsInfinity(available) ? MaxItemWidth : Math.Max(0, Math.Min(MaxItemWidth, share));
    }

    protected override Size MeasureOverride(Size available)
    {
        var count = Children.Count;
        var width = ItemWidth(available.Width, count);
        double height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, available.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(count == 0 ? 0 : (width * count) + (Spacing * (count - 1)), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var width = ItemWidth(final.Width, Children.Count);
        double x = 0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, 0, width, final.Height));
            x += width + Spacing;
        }
        return final;
    }
}
