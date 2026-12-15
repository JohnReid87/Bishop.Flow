using System;
using System.Windows;
using System.Windows.Media;

namespace Wafl.Tray;

/// <summary>
/// Maps a <see cref="TrayIconState"/> to the <see cref="ImageSource"/> shown in the tray.
/// Each state is drawn as a vector <see cref="DrawingGroup"/> on a 16x16 canvas — rings,
/// discs, arcs and chevrons — so no binary asset files are needed and the glyphs stay crisp
/// at any DPI. Animated states (Recording / Processing / Downloading) are pre-rendered as a
/// short list of frozen frames that a caller swaps on a timer at <see cref="FrameInterval"/>,
/// mirroring the cursor overlay's breathing ring and orbiting arc; Idle is a single static frame:
/// the app icon's mark, a "w" with its last arm in green, inked to contrast with the taskbar.
/// </summary>
internal static class TrayIconImageFactory
{
    /// <summary>How long each animation frame is shown. The frame counts below are chosen so a full
    /// cycle lands near the cursor overlay's timings (breathe ~1.6s, arc sweep ~1s).</summary>
    public static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(80);

    private static readonly Point Centre = new(8, 8);

    private static readonly Color Idle = Color.FromRgb(0x9E, 0x9E, 0x9E);        // grey
    private static readonly Color SignalGreen = Color.FromRgb(0x00, 0xFF, 0x41); // recording / processing
    private static readonly Color SignalBlue = Color.FromRgb(0x3E, 0x9B, 0xFF);  // downloading

    // The idle mark's ink: light on a dark taskbar, dark on a light one. The arc stays brand green,
    // a deeper shade on a light taskbar so it holds its contrast.
    private static readonly Color InkOnDarkTaskbar = Color.FromRgb(0xE6, 0xE6, 0xE6);
    private static readonly Color InkOnLightTaskbar = Color.FromRgb(0x1F, 0x1F, 0x1F);
    private static readonly Color AccentOnLightTaskbar = Color.FromRgb(0x00, 0xA8, 0x2B);

    // Faint track rings, carried as pre-multiplied ARGB straight from the design handoff.
    private static readonly Color ProcessingTrack = Color.FromArgb(0x29, 0x00, 0xFF, 0x41);
    private static readonly Color DownloadingTrack = Color.FromArgb(0x2E, 0x3E, 0x9B, 0xFF);

    // Per-state visual data: signal colour, frame count (≈ desired cycle ÷ FrameInterval(80ms):
    // Recording breathe ~1.6s, Processing sweep ~1.0s, Downloading sweep ~1.1s; Idle is static),
    // and the function that draws one frame at a given cycle phase. Holding all three in one table
    // keeps the per-state switch out of ColorFor / FrameCountFor / BuildFrame.
    private sealed record StateProfile(Color Color, int FrameCount, Func<double, ImageSource> Frame);

    // Idle: the brand mark, static. Also the fallback for any unmapped state. Its signal colour stays
    // grey, which is what the cursor overlay reads for idle.
    private static readonly StateProfile IdleProfile =
        new(Idle, 1, _ => BrandMark(InkOnDarkTaskbar, SignalGreen));

    private static readonly IReadOnlyList<ImageSource> IdleOnLightTaskbar =
        [BrandMark(InkOnLightTaskbar, AccentOnLightTaskbar)];

    private static readonly IReadOnlyDictionary<TrayIconState, StateProfile> Profiles =
        new Dictionary<TrayIconState, StateProfile>
        {
            [TrayIconState.Idle] = IdleProfile,

            // Recording: the faint halo breathes around the solid disc — the tray echo of the
            // overlay's breathing ring (swell out + fade as it grows, then back).
            [TrayIconState.Recording] = new(SignalGreen, 20, RecordingFrame),

            // Processing: a green arc sweeping clockwise around a faint track ring.
            [TrayIconState.Processing] = new(SignalGreen, 12, phase => CreateIcon(
                Ring(Centre, 6.2, ProcessingTrack, 1.5),
                ArcStroke(Centre, 6.2, startDeg: -90 + 360 * phase, sweepDeg: 90, SignalGreen, 2.0))),

            // Downloading: a blue arc sweeping around a faint track ring, with the static download
            // chevron at the centre — per the design brief's animated downloading glyph.
            [TrayIconState.Downloading] = new(SignalBlue, 14, phase => CreateIcon(
                Ring(Centre, 6.2, DownloadingTrack, 1.5),
                ArcStroke(Centre, 6.2, startDeg: -90 + 360 * phase, sweepDeg: 90, SignalBlue, 1.8),
                Chevron(SignalBlue))),
        };

    private static StateProfile ProfileFor(TrayIconState state) =>
        Profiles.TryGetValue(state, out var profile) ? profile : IdleProfile;

    // One frozen frame list per state, built once at class load. Glyph geometry never changes per
    // state, so the frames are reused across every transition rather than re-allocated.
    private static readonly IReadOnlyDictionary<TrayIconState, IReadOnlyList<ImageSource>> Frames =
        Enum.GetValues<TrayIconState>().ToDictionary(state => state, BuildFrames);

    /// <summary>Returns the resting (first) frozen frame for <paramref name="state"/>.</summary>
    public static ImageSource Create(TrayIconState state) =>
        (Frames.TryGetValue(state, out var frames) ? frames : Frames[TrayIconState.Idle])[0];

    /// <summary>
    /// The ordered animation frames for <paramref name="state"/>. Idle returns a single static frame,
    /// inked for a light or dark taskbar; the active states return a cycle the caller advances on a
    /// timer at <see cref="FrameInterval"/>.
    /// </summary>
    public static IReadOnlyList<ImageSource> CreateFrames(TrayIconState state, bool lightTaskbar = false)
    {
        IReadOnlyList<ImageSource> frames = Frames.TryGetValue(state, out var found) ? found : Frames[TrayIconState.Idle];
        return lightTaskbar && ReferenceEquals(frames, Frames[TrayIconState.Idle]) ? IdleOnLightTaskbar : frames;
    }

    /// <summary>True when <paramref name="state"/> has more than one frame and so should be cycled.</summary>
    public static bool IsAnimated(TrayIconState state) => FrameCountFor(state) > 1;

    /// <summary>The signal colour used for <paramref name="state"/> (also read by the cursor overlay dot).</summary>
    public static Color ColorFor(TrayIconState state) => ProfileFor(state).Color;

    private static int FrameCountFor(TrayIconState state) => ProfileFor(state).FrameCount;

    private static IReadOnlyList<ImageSource> BuildFrames(TrayIconState state)
    {
        StateProfile profile = ProfileFor(state);
        int count = profile.FrameCount;
        var frames = new ImageSource[count];
        for (int i = 0; i < count; i++)
        {
            // phase is the position in the cycle, 0 (inclusive) to 1 (exclusive). Ignored for Idle.
            frames[i] = profile.Frame((double)i / count);
        }

        return frames;
    }

    private static ImageSource RecordingFrame(double phase)
    {
        // s sweeps 0 -> 1 -> 0 over the cycle, so the halo breathes out and back smoothly and the
        // first and last frames meet. The halo grows as it fades, mirroring the overlay ring.
        double s = (1 - Math.Cos(2 * Math.PI * phase)) / 2.0;
        double radius = Lerp(5.7, 7.3, s);
        byte alpha = (byte)Math.Round(Lerp(0x80, 0x20, s));
        Color halo = Color.FromArgb(alpha, SignalGreen.R, SignalGreen.G, SignalGreen.B);

        return CreateIcon(
            Ring(Centre, radius, halo, 2.0),
            Disc(Centre, 5.2, SignalGreen));
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    /// <summary>
    /// The app icon's mark at tray size: a pointed lowercase "w" in <paramref name="ink"/>, its last
    /// arm lifted off with a gap and drawn in <paramref name="arc"/>. The app's .ico is drawn from the
    /// same paths, on a dark rounded square.
    /// </summary>
    private static ImageSource BrandMark(Color ink, Color arc)
    {
        var w = new GeometryDrawing(
            brush: null,
            RoundPen(ink, 1.7),
            Geometry.Parse("M 2.40 4.30 L 4.90 11.70 L 8.00 6.10 L 11.10 11.70"));
        var lastArm = new GeometryDrawing(
            brush: null,
            RoundPen(arc, 1.6),
            Geometry.Parse("M 12.06 8.86 L 13.60 4.30"));

        return CreateIcon(w, lastArm);
    }

    private static Pen RoundPen(Color color, double thickness) =>
        new(new SolidColorBrush(color), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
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
    internal static Geometry Arc(Point centre, double radius, double startDeg, double sweepDeg)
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

    internal static Point PointOnCircle(Point centre, double radius, double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new Point(centre.X + radius * Math.Cos(radians), centre.Y + radius * Math.Sin(radians));
    }
}
