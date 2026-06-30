using System;
using System.Windows;
using System.Windows.Media;

namespace Bishop.Flow.Tray;

/// <summary>
/// Maps a <see cref="TrayIconState"/> to the <see cref="ImageSource"/> shown in the tray.
/// Each state is drawn as a vector <see cref="DrawingGroup"/> on a 16x16 canvas — rings,
/// discs, arcs and chevrons — so no binary asset files are needed and the glyphs stay crisp
/// at any DPI. Frames are static (frozen); motion between Recording and Processing is implied
/// by the glyph shape, not animated.
/// </summary>
public static class TrayIconImageFactory
{
    private static readonly Point Centre = new(8, 8);

    private static readonly Color Idle = Color.FromRgb(0x9E, 0x9E, 0x9E);        // grey
    private static readonly Color SignalGreen = Color.FromRgb(0x00, 0xFF, 0x41); // recording / processing
    private static readonly Color SignalBlue = Color.FromRgb(0x3E, 0x9B, 0xFF);  // downloading

    // Faint halo / track rings, carried as pre-multiplied ARGB straight from the design handoff.
    private static readonly Color RecordingHalo = Color.FromArgb(0x66, 0x00, 0xFF, 0x41);
    private static readonly Color ProcessingTrack = Color.FromArgb(0x29, 0x00, 0xFF, 0x41);
    private static readonly Color DownloadingTrack = Color.FromArgb(0x2E, 0x3E, 0x9B, 0xFF);

    // One frozen icon per state, built once at class load. The glyphs never change, so there's
    // no reason to re-allocate an ImageSource on every state transition.
    private static readonly IReadOnlyDictionary<TrayIconState, ImageSource> Icons =
        Enum.GetValues<TrayIconState>().ToDictionary(state => state, BuildIcon);

    /// <summary>Returns a frozen icon for <paramref name="state"/>.</summary>
    public static ImageSource Create(TrayIconState state) =>
        Icons.TryGetValue(state, out var icon) ? icon : Icons[TrayIconState.Idle];

    /// <summary>The signal colour used for <paramref name="state"/> (also read by the cursor overlay dot).</summary>
    public static Color ColorFor(TrayIconState state) => state switch
    {
        TrayIconState.Idle => Idle,
        TrayIconState.Recording => SignalGreen,
        TrayIconState.Processing => SignalGreen,
        TrayIconState.Downloading => SignalBlue,
        _ => Idle,
    };

    private static ImageSource BuildIcon(TrayIconState state) => state switch
    {
        TrayIconState.Recording => CreateIcon(
            Ring(Centre, 6.5, RecordingHalo, 2.0),
            Disc(Centre, 5.2, SignalGreen)),
        TrayIconState.Processing => CreateIcon(
            Ring(Centre, 6.2, ProcessingTrack, 1.5),
            ArcStroke(Centre, 6.2, startDeg: -90, sweepDeg: 90, SignalGreen, 2.0)),
        TrayIconState.Downloading => CreateIcon(
            Ring(Centre, 6.2, DownloadingTrack, 1.5),
            Chevron(SignalBlue)),
        _ => CreateIcon(Ring(Centre, 6.2, Idle, 1.4)), // Idle: hollow grey ring
    };

    private static ImageSource CreateIcon(params Drawing[] drawings)
    {
        var group = new DrawingGroup();
        // A transparent 16x16 backdrop pins every glyph to the same canvas so they share one
        // scale when the tray renders them, regardless of each glyph's own stroke bounds.
        group.Children.Add(new GeometryDrawing(
            System.Windows.Media.Brushes.Transparent, pen: null,
            new RectangleGeometry(new Rect(0, 0, 16, 16))));
        foreach (var drawing in drawings)
            group.Children.Add(drawing);

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private static Drawing Ring(Point centre, double radius, Color color, double thickness) =>
        new GeometryDrawing(
            brush: null,
            new Pen(new SolidColorBrush(color), thickness),
            new EllipseGeometry(centre, radius, radius));

    private static Drawing Disc(Point centre, double radius, Color color) =>
        new GeometryDrawing(
            new SolidColorBrush(color),
            pen: null,
            new EllipseGeometry(centre, radius, radius));

    private static Drawing ArcStroke(Point centre, double radius, double startDeg, double sweepDeg, Color color, double thickness) =>
        new GeometryDrawing(
            brush: null,
            new Pen(new SolidColorBrush(color), thickness)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            },
            Arc(centre, radius, startDeg, sweepDeg));

    private static Drawing Chevron(Color color)
    {
        var figure = new PathFigure { StartPoint = new Point(5, 6.5), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new LineSegment(new Point(8, 9.8), isStroked: true));
        figure.Segments.Add(new LineSegment(new Point(11, 6.5), isStroked: true));
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        return new GeometryDrawing(
            brush: null,
            new Pen(new SolidColorBrush(color), 1.8)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            },
            geometry);
    }

    /// <summary>
    /// A stroked arc of <paramref name="sweepDeg"/> degrees on the circle at
    /// <paramref name="centre"/>/<paramref name="radius"/>, starting at <paramref name="startDeg"/>
    /// (0° = 3 o'clock, increasing clockwise).
    /// </summary>
    private static Geometry Arc(Point centre, double radius, double startDeg, double sweepDeg)
    {
        Point start = PointOnCircle(centre, radius, startDeg);
        Point end = PointOnCircle(centre, radius, startDeg + sweepDeg);

        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(
            end,
            new Size(radius, radius),
            rotationAngle: 0,
            isLargeArc: Math.Abs(sweepDeg) > 180,
            sweepDirection: sweepDeg >= 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
            isStroked: true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static Point PointOnCircle(Point centre, double radius, double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new Point(centre.X + radius * Math.Cos(radians), centre.Y + radius * Math.Sin(radians));
    }
}
