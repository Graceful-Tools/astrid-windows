using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Astrid.App;

/// <summary>
/// A task-details panel growing out of the edge beside the thing it opened from, over
/// <c>motion.panel</c> (DS7, DS32). Shared by the board's callout (task a069dc7f) and the list's
/// docked pane (task 0a8efae4), so the two reveals cannot drift into two different motions.
/// </summary>
/// <remarks>
/// <para>
/// Web's <c>calloutGrow</c>: a horizontal scale from <c>AstridCalloutRevealScale</c> to 1 and
/// opacity from 0 to 1, pinned at the edge facing the row or card. That is the leading edge when
/// the panel opens to its right, and the trailing edge when it opens to its left.
/// </para>
/// <para>
/// <c>motion.panel</c>'s ease is CSS's <c>ease-out</c>, which CSS defines as
/// <c>cubic-bezier(0, 0, 0.58, 1)</c>; Composition's cubic bezier takes those four numbers.
/// </para>
/// </remarks>
internal static class PanelReveal
{
    /// <summary>
    /// Grow <paramref name="panel"/> from its left edge, or from its right edge at
    /// <paramref name="width"/> when <paramref name="opensLeft"/>.
    /// </summary>
    public static void Grow(UIElement panel, bool opensLeft, double width, double height)
    {
        var visual = ElementCompositionPreview.GetElementVisual(panel);
        visual.CenterPoint = new System.Numerics.Vector3(
            opensLeft ? (float)width : 0f, (float)(height / 2), 0f);

        // Windows' "Animation effects" off is the reader asking for no motion (DS17): the panel
        // simply appears.
        if (!Motion.Allowed)
        {
            visual.Scale = System.Numerics.Vector3.One;
            visual.Opacity = 1f;
            return;
        }

        var start = (float)Number("AstridCalloutRevealScale", 1);
        var duration = TimeSpan.FromMilliseconds(Number("AstridPanelMs", 0));
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(
            new System.Numerics.Vector2(0f, 0f), new System.Numerics.Vector2(0.58f, 1f));

        var grow = compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(0f, new System.Numerics.Vector3(start, 1f, 1f));
        grow.InsertKeyFrame(1f, System.Numerics.Vector3.One, ease);
        grow.Duration = duration;

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, ease);
        fade.Duration = duration;

        visual.StartAnimation("Scale", grow);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>
    /// A design number from the application's resources, with the value that leaves the panel
    /// still if it is missing: a missing resource should cost the animation, never the panel.
    /// </summary>
    private static double Number(string key, double fallback) =>
        Application.Current.Resources.TryGetValue(key, out var found) && found is double value
            ? value
            : fallback;
}
