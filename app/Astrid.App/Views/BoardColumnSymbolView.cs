using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Storage.Streams;
using Windows.UI;

namespace Astrid.App.Views;

/// <summary>
/// The state symbol leading a board column's header (task e7aa0a0c, register DS40/DS41).
/// </summary>
/// <remarks>
/// <para>
/// <b>Which</b> symbol is the core's (<c>BoardColumnView.Symbol</c>, the rules door's
/// <c>boardColumnSymbol</c>). <b>The art</b> is the shared file, vendored at
/// <c>design/assets/board-state/</c> and copied beside the executable: it is drawn as it is, with
/// its <c>currentColor</c> set to the theme's muted ink, so nothing here retypes a path that could
/// drift from iOS's and the Mac's.
/// </para>
/// <para>
/// DS40's three accents are the client's, drawn under the line art so its stroke stays on top:
/// Ready's lamp lit green, a yellow glow around Ideas' bulb, and sand in Waiting's hourglass. Two
/// symbols move — the sand falls and Doing's gear turns once every 8 seconds — both phased from the
/// wall clock so every copy on screen agrees, and both stand still under reduced motion (DS17,
/// <see cref="Motion.Allowed"/>).
/// </para>
/// <para>
/// Decorative to a screen reader: the column's name beside it says the same thing in words.
/// </para>
/// </remarks>
public sealed class BoardColumnSymbolView : Grid
{
    /// <summary>The art's drawn size. It sits centred in the cards' 32-wide leading-control slot.</summary>
    public const double ArtSize = 20;

    /// <summary>The art's own grid: every file is a 24-unit viewBox.</summary>
    private const double Grid24 = 24;

    private const long GearTurnMs = 8000;
    private const long SandFallMs = 1500;

    private static readonly Dictionary<string, string?> Files = [];

    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(
        nameof(Symbol),
        typeof(string),
        typeof(BoardColumnSymbolView),
        new PropertyMetadata(null, (d, _) => ((BoardColumnSymbolView)d).Redraw()));

    private readonly Canvas _accents = new() { Width = Grid24, Height = Grid24 };
    private readonly Image _art = new() { Stretch = Stretch.Uniform, RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5) };
    private Storyboard? _motion;
    private long _motionPeriodMs;
    private int _generation;

    public BoardColumnSymbolView()
    {
        Width = ArtSize;
        Height = ArtSize;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        // Under the art, so the line art's stroke draws over the fills.
        Children.Add(new Viewbox { Child = _accents, Stretch = Stretch.Uniform });
        Children.Add(_art);
        ActualThemeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
        Unloaded += (_, _) => StopMotion();
    }

    /// <summary><c>ideas</c>, <c>ready</c>, <c>doing</c>, <c>waiting</c>, <c>results</c>, <c>done</c>, or null for none.</summary>
    public string? Symbol
    {
        get => (string?)GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    private async void Redraw()
    {
        var generation = ++_generation;
        StopMotion();
        _accents.Children.Clear();
        _art.Source = null;
        _art.RenderTransform = null;

        if (Symbol is not { Length: > 0 } name || !IsLoaded || Read(name) is not { } svg)
        {
            return;
        }

        var ink = Colour("AstridTextMuted");
        var source = new SvgImageSource();
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(Encoding.UTF8.GetBytes(Inked(svg, ink)));
                await writer.StoreAsync();
                await writer.FlushAsync();
            }

            stream.Seek(0);
            await source.SetSourceAsync(stream);
        }
        catch (Exception)
        {
            // A header without its symbol is a better failure than a board that will not draw.
            return;
        }

        if (generation != _generation)
        {
            return;
        }

        _art.Source = source;
        DrawAccents(name);
        StartMotion();
    }

    /// <summary>The vendored file, read once per process; null when it is missing from the install.</summary>
    private static string? Read(string name)
    {
        lock (Files)
        {
            if (!Files.TryGetValue(name, out var svg))
            {
                var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "BoardState", $"board-state-{name}.svg");
                svg = File.Exists(path) ? File.ReadAllText(path) : null;
                Files[name] = svg;
            }

            return svg;
        }
    }

    /// <summary>The art in <paramref name="ink"/>: the file's one colour is <c>currentColor</c>.</summary>
    internal static string Inked(string svg, Color ink)
    {
        var rgb = FormattableString.Invariant($"rgb({ink.R},{ink.G},{ink.B})");
        var opacity = FormattableString.Invariant($"{ink.A / 255.0:0.###}");
        return svg.Replace("stroke=\"currentColor\"", $"stroke=\"{rgb}\" stroke-opacity=\"{opacity}\"", StringComparison.Ordinal);
    }

    private Color Colour(string key) =>
        ThemeBrushes.For(this, key) is SolidColorBrush brush ? brush.Color : Microsoft.UI.Colors.Gray;

    private void DrawAccents(string name)
    {
        switch (name)
        {
            case "ready":
                // The lowest lamp, lit (`circle cx=12 cy=17 r=2.1` in the art).
                Add(new Ellipse { Width = 4.2, Height = 4.2, Fill = new SolidColorBrush(Colour("AstridSuccess")) }, 9.9, 14.9);
                break;

            case "ideas":
                // A yellow glow around the bulb, clear at the filament.
                var warm = Colour("AstridWarning");
                var glow = new RadialGradientBrush();
                glow.GradientStops.Add(new GradientStop { Color = WithAlpha(warm, 0x26), Offset = 0 });
                glow.GradientStops.Add(new GradientStop { Color = WithAlpha(warm, 0x8C), Offset = 0.55 });
                glow.GradientStops.Add(new GradientStop { Color = WithAlpha(warm, 0x00), Offset = 1 });
                Add(new Ellipse { Width = 17, Height = 17, Fill = glow }, 3.5, 1.5);
                break;

            case "waiting":
                var sand = new SolidColorBrush(Colour("AstridWarning"));
                // What is left above the neck, and the pile below it.
                Add(new Polygon { Points = Points((9.4, 7.6), (14.6, 7.6), (12, 10.6)), Fill = sand }, 0, 0);
                Add(new Polygon { Points = Points((8.3, 20.2), (15.7, 20.2), (15.2, 18.9), (12, 16.6), (8.8, 18.9)), Fill = sand }, 0, 0);
                // The stream through the neck. Its dashes are what fall.
                var stream = new Line
                {
                    X1 = 12, Y1 = 11.6, X2 = 12, Y2 = 16.8,
                    Stroke = sand,
                    StrokeThickness = 1.2,
                    StrokeDashArray = [0.9, 1.1],
                    StrokeDashCap = PenLineCap.Round,
                };
                Add(stream, 0, 0);
                _motion = Loop(stream, "StrokeDashOffset", 2, 0, SandFallMs, dependent: true);
                _motionPeriodMs = SandFallMs;
                break;

            case "doing":
                var turn = new RotateTransform();
                _art.RenderTransform = turn;
                _motion = Loop(turn, nameof(RotateTransform.Angle), 0, 360, GearTurnMs, dependent: false);
                _motionPeriodMs = GearTurnMs;
                break;
        }
    }

    private void Add(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        _accents.Children.Add(element);
    }

    private static Storyboard Loop(DependencyObject target, string property, double from, double to, long periodMs, bool dependent)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(periodMs),
            RepeatBehavior = RepeatBehavior.Forever,
            EnableDependentAnimation = dependent,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        return storyboard;
    }

    /// <summary>
    /// Runs the symbol's motion, phased from the wall clock so two copies agree; under reduced
    /// motion it stays at its first frame.
    /// </summary>
    private void StartMotion()
    {
        if (_motion is null || !Motion.Allowed)
        {
            return;
        }

        _motion.Begin();
        _motion.Seek(TimeSpan.FromMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % _motionPeriodMs));
    }

    private void StopMotion()
    {
        _motion?.Stop();
        _motion = null;
    }

    private static Color WithAlpha(Color colour, byte alpha) =>
        Color.FromArgb(alpha, colour.R, colour.G, colour.B);

    private static PointCollection Points(params (double X, double Y)[] points)
    {
        var collection = new PointCollection();
        foreach (var (x, y) in points)
        {
            collection.Add(new Windows.Foundation.Point(x, y));
        }

        return collection;
    }
}
