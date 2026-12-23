using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using TrackCore.App.Services;

namespace TrackCore.App.Rendering;

/// <summary>
/// Bild des Start-Intros zu einem beliebigen Zeitpunkt: Ein Blitz schlägt von oben nach unten durch die Mitte ein und
/// hinterlässt das Logo, darunter erscheinen Name und Untertitel. Die Ebenen entstehen einmal vorab, danach werden sie nur
/// noch gemischt. Das bleibt auch ohne Grafikkarte flüssig.
/// </summary>
internal sealed class IntroScene
{
    /// <summary>Sekunden bis zum Einschlag. Der Knall in start.wav liegt an derselben Stelle (tools/make_sound.py).</summary>
    public const double Strike = 0.4;

    /// <summary>Ab hier steht das Bild; nur der Schein des Logos lebt noch.</summary>
    public const double Settled = Strike + 1.1;

    private static readonly Color Night = Color.Parse("#05080D");
    private static readonly Color Cyan = Color.Parse("#22D8FF");
    private static readonly Color Ice = Color.Parse("#F2FDFF");

    // Helligkeit nach dem Einschlag (Sekunden, Wert). Ein Lichtblitz und ein schwaches Nachzucken, mehr nicht: Schnelles
    // Flackern über das ganze Bild kann bei lichtempfindlichen Menschen Anfälle auslösen.
    private static readonly (double At, double Value)[] ChannelLight = [(0, 1), (0.07, 0.9), (0.1, 0.45), (0.13, 1), (0.24, 0.6), (0.62, 0)];
    private static readonly (double At, double Value)[] BranchLight = [(0, 1), (0.06, 0.8), (0.1, 0.25), (0.13, 0.7), (0.36, 0)];
    private static readonly (double At, double Value)[] FlashLight = [(0, 0.97), (0.03, 0.75), (0.09, 0.12), (0.13, 0.2), (0.22, 0)];
    private static readonly (double At, double Value)[] AfterglowLight = [(0, 1), (0.09, 0.6), (0.13, 0.75), (0.6, 0)];

    private readonly double _scaling;
    private readonly Rect _bounds;
    private readonly Point _center;
    private readonly double _logoSize;
    private readonly double _unit;
    private readonly IImmutableBrush _night = new SolidColorBrush(Night).ToImmutable();
    private readonly IImmutableBrush _day;
    private readonly List<Point> _path;
    private readonly Layer _head;
    private readonly Layer _flash;
    private readonly Layer _afterglow;
    private readonly Layer _channel;
    private readonly Layer _branches;
    private readonly Layer _halo;
    private readonly Layer _logo;
    private readonly Layer _heat;
    private readonly Layer _name;
    private readonly Layer _tagline;

    /// <param name="size">Größe des Fensters.</param>
    /// <param name="scaling">Pixel je Einheit, damit die Ebenen scharf sind.</param>
    /// <param name="resources">Schriften, Farben und Logo der App.</param>
    public IntroScene(Size size, double scaling, IResourceHost resources)
    {
        T Find<T>(string key) => (T)resources.FindResource(key)!;

        _scaling = scaling;
        _bounds = new Rect(size);
        _unit = Math.Min(size.Width / 1440, size.Height / 920);
        _logoSize = 330 * _unit;
        _center = new Point(size.Width / 2, (size.Height / 2) - (78 * _unit));
        _day = Find<IBrush>("BgBrush").ToImmutable();
        _flash = Light(_bounds, "#F4FDFF", "#BDF3FF", "#58CDEE");
        _afterglow = Light(_bounds, "#1C9CCB", "#0F5F86", "#00121820");
        _head = Light(new Rect(-90 * _unit, -90 * _unit, 180 * _unit, 180 * _unit), "#F2FDFF", "#2822D8FF", "#0022D8FF");

        var random = new Random(46);
        var channel = _path = Channel(random);
        var strand = Channel(random);
        _channel = Render(Around(channel, 90), context =>
        {
            Lightning(context, strand, 1.6);
            Lightning(context, channel, 5);
        });
        var branches = Branches(channel, random);
        _branches = Render(Around([.. branches.SelectMany(b => b.Points)], 60), context =>
        {
            foreach (var (points, width) in branches)
            {
                Lightning(context, points, width);
            }
        });

        var logo = new Rect(_center.X - (_logoSize / 2), _center.Y - (_logoSize / 2), _logoSize, _logoSize);
        using var file = typeof(IntroScene).Assembly.GetManifestResourceStream("logo-512.png")!;
        using var image = new Bitmap(file);
        _logo = Render(logo, context =>
        {
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(image, logo);
            }
        });
        var toLogo = new MatrixTransform(Matrix.CreateTranslation(-128, -128) * Matrix.CreateScale(_logoSize / 256, _logoSize / 256) * Matrix.CreateTranslation(_center.X, _center.Y));
        var rim = Geometry.Parse("M110.68,12 Q128,2 145.32,12 L219.8,55 Q237.12,65 237.12,85 L237.12,171 Q237.12,191 219.8,201 L145.32,244 Q128,254 110.68,244 L36.2,201 Q18.88,191 18.88,171 L18.88,85 Q18.88,65 36.2,55 Z").Clone();
        var bolt = Geometry.Parse("M186,20 L148.85,108 L198,111 L70,236 L107.15,148 L58,145 Z").Clone();
        rim.Transform = bolt.Transform = toLogo;
        _halo = Render(logo.Inflate(80 * _unit), context =>
        {
            Glow(context, rim, 120, 0.5);
            Glow(context, bolt, 120, 0.4);
        });
        _heat = Render(logo.Inflate(20 * _unit), context =>
        {
            context.DrawGeometry(null, Pen(Color.Parse("#A8F3FF"), 1, 3.5), rim);
            Glow(context, bolt, 40, 0.8);
            context.DrawGeometry(new SolidColorBrush(Ice), null, bolt);
        });
        _name = Text(Branding.Name, Find<FontFamily>("DisplayFont"), FontWeight.Bold, 78, 1.2, Find<IBrush>("TextBrush"), 262);
        _tagline = Text(Branding.Tagline, Find<FontFamily>("UiFont"), FontWeight.Medium, 22, 0.4, Find<IBrush>("Brand.WordBrush"), 326);
    }

    /// <summary>Zeichnet den Moment <paramref name="time"/> (Sekunden seit Beginn).</summary>
    public void Draw(ImmediateDrawingContext context, double time)
    {
        var after = time - Strike;
        if (time < 0.1)
        {
            // Unter dem dunklen Grund mitzeichnen: So liegen alle Ebenen schon auf der Grafikkarte, und beim Einschlag stockt nichts.
            foreach (var layer in (Layer[])[_flash, _afterglow, _channel, _branches, _halo, _logo, _heat, _name, _tagline])
            {
                Put(context, layer, 0.004);
            }
        }

        using (context.PushOpacity(Ramp(time, 0, 0.12), _bounds))
        {
            context.FillRectangle(after < 0 ? _night : _day, _bounds);
        }

        if (after < 0)
        {
            if (after > -0.1)
            {
                // Der Blitz schießt in einer Zehntelsekunde nach unten, vorn ein gleißender Kopf.
                var depth = Math.Pow(Ramp(after, -0.1, 0), 1.6) * _bounds.Height;
                using (context.PushClip(_bounds.WithHeight(depth)))
                {
                    Put(context, _channel, 0.85);
                    Put(context, _branches, 0.55);
                }

                var head = _path.MinBy(p => Math.Abs(p.Y - depth));
                using (context.PushPreTransform(Matrix.CreateTranslation(head.X, depth)))
                {
                    Put(context, _head, 1);
                }
            }

            return;
        }

        Put(context, _afterglow, Curve(AfterglowLight, after));
        Put(context, _channel, Curve(ChannelLight, after));
        Put(context, _branches, Curve(BranchLight, after));

        var zoom = 1 + (0.1 * (1 - EaseOut(Ramp(after, 0, 0.45))));
        using (context.PushPreTransform(Matrix.CreateTranslation(-_center.X, -_center.Y) * Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(_center.X, _center.Y)))
        {
            Put(context, _halo, Ramp(after, 0, 0.1) * (0.5 + (0.5 * (1 - EaseOut(Ramp(after, 0.15, 1)))) - (0.08 * (1 - Math.Cos(Math.Max(0, after - 0.9) * 3)))));
            Put(context, _logo, Ramp(after, 0.04, 0.24));

            // Der Strom läuft vom Einschlag an beiden Seiten des Sechskants nach unten und verglüht.
            using (context.PushClip(_heat.Area.WithHeight(_heat.Area.Height * Ramp(after, 0, 0.18))))
            {
                Put(context, _heat, 1 - EaseOut(Ramp(after, 0.18, 0.9)));
            }
        }

        Put(context, _flash, Curve(FlashLight, after));
        Put(context, _name, EaseOut(Ramp(after, 0.42, 0.85)));
        Put(context, _tagline, EaseOut(Ramp(after, 0.68, Settled - Strike)));
    }

    private static double Ramp(double value, double from, double to) => Math.Clamp((value - from) / (to - from), 0, 1);

    private static double EaseOut(double x) => 1 - Math.Pow(1 - x, 3);

    /// <summary>Wert zwischen zwei Stützstellen (davor der erste, danach der letzte).</summary>
    private static double Curve((double At, double Value)[] curve, double at)
    {
        var next = Array.FindIndex(curve, k => k.At > at);
        if (next <= 0)
        {
            return next == 0 ? curve[0].Value : curve[^1].Value;
        }

        var (from, to) = (curve[next - 1], curve[next]);
        return from.Value + ((to.Value - from.Value) * Ramp(at, from.At, to.At));
    }

    private static void Put(ImmediateDrawingContext context, Layer layer, double opacity)
    {
        if (opacity > 0)
        {
            using (context.PushOpacity(opacity, layer.Area))
            {
                context.DrawBitmap(layer.Image, new Rect(layer.Image.PixelSize.ToSize(1)), layer.Area);
            }
        }
    }

    /// <summary>Punkt im Logo; Koordinaten von −128 bis 128 wie in der Vorlage (tools/make_icon.py).</summary>
    private Point InLogo(double x, double y) => _center + (new Point(x, y) * (_logoSize / 256));

    /// <summary>Hauptblitz von Rand zu Rand. In der Mitte folgt er der Blitzform des Logos.</summary>
    private List<Point> Channel(Random random)
    {
        var (width, height) = _bounds.Size;
        Point[] corners =
        [
            new((width / 2) + (0.13 * height), -0.02 * height), InLogo(58, -108), InLogo(-25, -2), InLogo(25, 2),
            InLogo(-58, 108), new((width / 2) - (0.2 * height), 1.02 * height),
        ];
        double[] roughness = [0.16, 0.05, 0.05, 0.05, 0.16];
        List<Point> points = [corners[0]];
        for (var i = 1; i < corners.Length; i++)
        {
            Jag(points, corners[i - 1], corners[i], roughness[i - 1], random);
        }

        return points;
    }

    /// <summary>Seitenäste, die vom Hauptblitz schräg nach unten wegführen, jeder mit einem dünneren Zweig.</summary>
    private List<(List<Point> Points, double Width)> Branches(List<Point> channel, Random random)
    {
        var height = _bounds.Height;
        List<(List<Point>, double)> result = [];
        foreach (var (at, angle, length) in ((double, double, double)[])[(0.05, 40, 0.2), (0.12, -48, 0.3), (0.21, 52, 0.24), (0.68, -50, 0.24), (0.78, 46, 0.26), (0.88, -38, 0.12)])
        {
            var start = channel.MinBy(p => Math.Abs(p.Y - (at * height)));
            var end = Away(start, angle, length * height);
            List<Point> branch = [start];
            Jag(branch, start, end, 0.17, random);
            result.Add((branch, 2.6));

            var fork = branch[branch.Count / 2];
            List<Point> twig = [fork];
            Jag(twig, fork, Away(fork, angle * 0.35, length * height * 0.45), 0.18, random);
            result.Add((twig, 1.5));
        }

        return result;

        static Point Away(Point from, double angle, double length)
        {
            var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
            return from + new Point(sin * length, cos * length);
        }
    }

    /// <summary>Gezackte Linie: Die Mitte jedes Stücks wird seitlich verschoben, bis die Stücke kurz sind.</summary>
    private void Jag(List<Point> points, Point from, Point to, double roughness, Random random)
    {
        var way = to - from;
        if (Math.Sqrt((way.X * way.X) + (way.Y * way.Y)) < 26 * _unit)
        {
            points.Add(to);
            return;
        }

        var shift = (random.NextDouble() - 0.5) * 2 * roughness;
        var middle = from + (way / 2) + new Point(-way.Y * shift, way.X * shift);
        Jag(points, from, middle, roughness, random);
        Jag(points, middle, to, roughness, random);
    }

    /// <summary>Scharfer weißer Kern, cyanfarbener Rand, weicher Schein aus übereinanderliegenden Strichen.</summary>
    private void Lightning(DrawingContext context, List<Point> points, double width)
    {
        var line = new PolylineGeometry(points, isFilled: false);
        Glow(context, line, width * 24, 0.5);
        context.DrawGeometry(null, Pen(Color.Parse("#7FEBFF"), 1, width * 2, PenLineJoin.Miter), line);
        context.DrawGeometry(null, Pen(Ice, 1, width, PenLineJoin.Miter), line);
    }

    private void Glow(DrawingContext context, Geometry shape, double width, double strength)
    {
        const int steps = 20;
        for (var i = 1; i <= steps; i++)
        {
            // Nach außen immer blasser, sonst hätte der Schein eine sichtbare Kante.
            var part = i / (double)steps;
            context.DrawGeometry(null, Pen(Cyan, strength * 0.18 * (1.02 - part), width * part * part), shape);
        }
    }

    private Pen Pen(Color color, double opacity, double width, PenLineJoin join = PenLineJoin.Round) =>
        new(new SolidColorBrush(color, opacity), width * _unit, lineJoin: join, lineCap: PenLineCap.Round);

    /// <summary>Lichtschein von der Mitte zum Rand. Ein Achtel der Auflösung genügt dafür.</summary>
    private Layer Light(Rect area, string center, string middle, string edge)
    {
        var whole = area == _bounds;
        var middlePoint = new RelativePoint(whole ? _center : area.Center, RelativeUnit.Absolute);
        var brush = new RadialGradientBrush
        {
            Center = middlePoint,
            GradientOrigin = middlePoint,
            RadiusX = new RelativeScalar(area.Width * (whole ? 0.62 : 0.5), RelativeUnit.Absolute),
            RadiusY = new RelativeScalar(area.Height * (whole ? 1.05 : 0.5), RelativeUnit.Absolute),
            GradientStops = [new GradientStop(Color.Parse(center), 0), new GradientStop(Color.Parse(middle), 0.35), new GradientStop(Color.Parse(edge), 1)],
        };
        return Render(area, context => context.DrawRectangle(brush, null, area), 0.125);
    }

    /// <summary>Eine Zeile, waagerecht zentriert; <paramref name="below"/> = Abstand der Zeilenmitte von der Logomitte.</summary>
    private Layer Text(string text, FontFamily family, FontWeight weight, double size, double spacing, IBrush brush, double below)
    {
        var layout = new TextLayout(text, new Typeface(family, weight: weight), size * _unit, brush, letterSpacing: spacing * _unit);
        var origin = new Point(_center.X - (layout.WidthIncludingTrailingWhitespace / 2), _center.Y + (below * _unit) - (layout.Height / 2));
        return Render(new Rect(origin, new Size(layout.WidthIncludingTrailingWhitespace, layout.Height)), context => layout.Draw(context, origin));
    }

    private Rect Around(List<Point> points, double margin)
    {
        var (left, right) = (points.Min(p => p.X), points.Max(p => p.X));
        var (top, bottom) = (points.Min(p => p.Y), points.Max(p => p.Y));
        return new Rect(left, top, right - left, bottom - top).Inflate(margin * _unit).Intersect(_bounds);
    }

    private Layer Render(Rect area, Action<DrawingContext> draw, double detail = 1)
    {
        var scaling = _scaling * detail;
        var pixels = PixelRect.FromRect(area, scaling); // ganze Pixel, sonst wäre die Schrift unscharf
        area = pixels.ToRect(scaling);
        var image = new RenderTargetBitmap(pixels.Size, new Vector(96 * scaling, 96 * scaling));
        using var context = image.CreateDrawingContext();
        using (context.PushTransform(Matrix.CreateTranslation(-area.X, -area.Y)))
        {
            draw(context);
        }

        return new Layer(image, area);
    }

    private sealed record Layer(Bitmap Image, Rect Area);
}
