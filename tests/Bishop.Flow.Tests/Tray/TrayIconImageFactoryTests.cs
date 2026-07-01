using System.Linq;
using System.Windows;
using System.Windows.Media;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Tray;

public class TrayIconImageFactoryTests
{
    [Theory]
    [InlineData(TrayIconState.Idle, 0x9E, 0x9E, 0x9E)]
    [InlineData(TrayIconState.Recording, 0x00, 0xFF, 0x41)]
    [InlineData(TrayIconState.Processing, 0x00, 0xFF, 0x41)]
    [InlineData(TrayIconState.Downloading, 0x3E, 0x9B, 0xFF)]
    public void ColorFor_MapsEachStateToItsColour(TrayIconState state, byte r, byte g, byte b)
    {
        Color color = TrayIconImageFactory.ColorFor(state);

        Assert.Equal(Color.FromRgb(r, g, b), color);
    }

    [Fact]
    public void Create_ReturnsFrozenImage()
    {
        ImageSource image = TrayIconImageFactory.Create(TrayIconState.Recording);

        Assert.True(image.IsFrozen);
    }

    [Theory]
    [InlineData(TrayIconState.Idle)]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void Create_ReturnsTheSameCachedInstancePerState(TrayIconState state)
    {
        ImageSource first = TrayIconImageFactory.Create(state);
        ImageSource second = TrayIconImageFactory.Create(state);

        Assert.Same(first, second);
    }

    [Fact]
    public void Create_ReturnsADistinctImagePerState()
    {
        ImageSource idle = TrayIconImageFactory.Create(TrayIconState.Idle);
        ImageSource recording = TrayIconImageFactory.Create(TrayIconState.Recording);

        Assert.NotSame(idle, recording);
    }

    [Fact]
    public void Create_ReturnsTheFirstAnimationFrame()
    {
        ImageSource resting = TrayIconImageFactory.Create(TrayIconState.Processing);
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Processing);

        Assert.Same(frames[0], resting);
    }

    [Theory]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void CreateFrames_AnimatedStatesHaveMultipleFrozenFrames(TrayIconState state)
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(state);

        Assert.True(frames.Count > 1);
        Assert.True(TrayIconImageFactory.IsAnimated(state));
        Assert.All(frames, frame => Assert.True(frame.IsFrozen));
    }

    [Fact]
    public void CreateFrames_IdleIsASingleStaticFrame()
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Idle);

        Assert.Single(frames);
        Assert.False(TrayIconImageFactory.IsAnimated(TrayIconState.Idle));
    }

    [Fact]
    public void CreateFrames_ReturnsTheSameCachedListPerState()
    {
        IReadOnlyList<ImageSource> first = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);
        IReadOnlyList<ImageSource> second = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);

        Assert.Same(first, second);
    }

    // ---------------------------------------------------------------------
    // Geometry-walk assertions. The shallow tests above never inspect what is
    // actually drawn, so every mutant in the geometry/interpolation/trig/pen
    // math survived. These walk the DrawingGroup and assert the drawn content:
    // the transparent backdrop, ring/disc/arc/chevron geometry, and the
    // per-frame interpolation curves. No production change is needed for the
    // walk (Arc/PointOnCircle are made internal only for the boundary-flag
    // tests at the bottom).
    // ---------------------------------------------------------------------

    private static IReadOnlyList<GeometryDrawing> Glyphs(ImageSource image) =>
        ((DrawingGroup)((DrawingImage)image).Drawing).Children.Cast<GeometryDrawing>().ToList();

    private static EllipseGeometry Ellipse(GeometryDrawing drawing) => (EllipseGeometry)drawing.Geometry;

    private static PathFigure Figure(GeometryDrawing drawing) => ((PathGeometry)drawing.Geometry).Figures[0];

    private static Color PenColor(GeometryDrawing drawing) => ((SolidColorBrush)drawing.Pen.Brush).Color;

    private static Color FillColor(GeometryDrawing drawing) => ((SolidColorBrush)drawing.Brush).Color;

    [Theory]
    [InlineData(TrayIconState.Idle)]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void Create_FirstGlyphIsTheTransparent16x16Backdrop(TrayIconState state)
    {
        GeometryDrawing backdrop = Glyphs(TrayIconImageFactory.Create(state))[0];

        Assert.Null(backdrop.Pen);
        Assert.Equal(Colors.Transparent, FillColor(backdrop));
        Assert.Equal(new Rect(0, 0, 16, 16), ((RectangleGeometry)backdrop.Geometry).Rect);
    }

    [Fact]
    public void Idle_IsTheBackdropPlusOneHollowGreyRing()
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.Create(TrayIconState.Idle));

        Assert.Equal(2, glyphs.Count);

        GeometryDrawing ring = glyphs[1];
        Assert.Null(ring.Brush);
        Assert.Equal(Color.FromRgb(0x9E, 0x9E, 0x9E), PenColor(ring));
        Assert.Equal(1.4, ring.Pen.Thickness);
        Assert.Equal(new Point(8, 8), Ellipse(ring).Center);
        Assert.Equal(6.2, Ellipse(ring).RadiusX, 3);
        Assert.Equal(6.2, Ellipse(ring).RadiusY, 3);
    }

    [Theory]
    // frame index (of 20), halo radius, halo alpha — s = (1 - cos(2*pi*phase))/2
    // sweeps 0 -> 0.5 -> 1 across phases 0, 0.25, 0.5, so radius Lerp(5.7,7.3,s)
    // grows as alpha Lerp(0x80,0x20,s) fades.
    [InlineData(0, 5.7, 0x80)]
    [InlineData(5, 6.5, 0x50)]
    [InlineData(10, 7.3, 0x20)]
    public void Recording_HaloBreathesOutAndFadesAcrossTheCycle(int frame, double haloRadius, byte haloAlpha)
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.CreateFrames(TrayIconState.Recording)[frame]);

        Assert.Equal(3, glyphs.Count);

        GeometryDrawing halo = glyphs[1];
        Assert.Equal(haloRadius, Ellipse(halo).RadiusX, 3);
        Assert.Equal(2.0, halo.Pen.Thickness);
        Color color = PenColor(halo);
        Assert.Equal(haloAlpha, color.A);
        Assert.Equal(0x00, color.R);
        Assert.Equal(0xFF, color.G);
        Assert.Equal(0x41, color.B);

        GeometryDrawing disc = glyphs[2];
        Assert.Null(disc.Pen);
        Assert.Equal(Color.FromRgb(0x00, 0xFF, 0x41), FillColor(disc));
        Assert.Equal(new Point(8, 8), Ellipse(disc).Center);
        Assert.Equal(5.2, Ellipse(disc).RadiusX, 3);
    }

    [Theory]
    // frame index (of 12), arc start X, arc start Y. startDeg = -90 + 360*phase,
    // so frame 0 starts at 12 o'clock and frame 6 (phase 0.5) is 180 deg away.
    [InlineData(0, 8.0, 1.8)]
    [InlineData(3, 14.2, 8.0)]
    [InlineData(6, 8.0, 14.2)]
    public void Processing_ArcStartSweepsClockwiseWithThePhase(int frame, double startX, double startY)
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.CreateFrames(TrayIconState.Processing)[frame]);

        Assert.Equal(3, glyphs.Count);
        Point start = Figure(glyphs[2]).StartPoint;
        Assert.Equal(startX, start.X, 3);
        Assert.Equal(startY, start.Y, 3);
    }

    [Fact]
    public void Processing_HasAFaintGreenTrackRingUnderAGreenArc()
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.Create(TrayIconState.Processing));

        GeometryDrawing track = glyphs[1];
        Assert.Equal(Color.FromArgb(0x29, 0x00, 0xFF, 0x41), PenColor(track));
        Assert.Equal(1.5, track.Pen.Thickness);
        Assert.Equal(6.2, Ellipse(track).RadiusX, 3);

        GeometryDrawing arc = glyphs[2];
        Assert.Equal(Color.FromRgb(0x00, 0xFF, 0x41), PenColor(arc));
        Assert.Equal(2.0, arc.Pen.Thickness);
    }

    [Theory]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void AnimatedArc_IsStrokedWithRoundLineCaps(TrayIconState state)
    {
        Pen pen = Glyphs(TrayIconImageFactory.Create(state))[2].Pen;

        Assert.Equal(PenLineCap.Round, pen.StartLineCap);
        Assert.Equal(PenLineCap.Round, pen.EndLineCap);
    }

    [Theory]
    // frame index (of 14), arc start X, arc start Y. Same -90 + 360*phase sweep.
    // Frame 4 (phase 2/7) lands off the vertical axis so a -90 - 360*phase sign
    // flip moves the start point observably (frames 0 and 7 are sign-symmetric).
    [InlineData(0, 8.0, 1.8)]
    [InlineData(4, 14.045, 9.38)]
    [InlineData(7, 8.0, 14.2)]
    public void Downloading_ArcStartSweepsWithThePhase(int frame, double startX, double startY)
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.CreateFrames(TrayIconState.Downloading)[frame]);

        Assert.Equal(4, glyphs.Count);
        Point start = Figure(glyphs[2]).StartPoint;
        Assert.Equal(startX, start.X, 3);
        Assert.Equal(startY, start.Y, 3);
    }

    [Fact]
    public void Downloading_HasBlueTrackAndArc()
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.Create(TrayIconState.Downloading));

        Assert.Equal(4, glyphs.Count);

        GeometryDrawing track = glyphs[1];
        Assert.Equal(Color.FromArgb(0x2E, 0x3E, 0x9B, 0xFF), PenColor(track));
        Assert.Equal(1.5, track.Pen.Thickness);

        GeometryDrawing arc = glyphs[2];
        Assert.Equal(Color.FromRgb(0x3E, 0x9B, 0xFF), PenColor(arc));
        Assert.Equal(1.8, arc.Pen.Thickness);
    }

    [Fact]
    public void Downloading_CentreChevronIsAnOpenBlueVWithRoundJoins()
    {
        GeometryDrawing chevron = Glyphs(TrayIconImageFactory.Create(TrayIconState.Downloading))[3];

        Assert.Null(chevron.Brush);
        Assert.Equal(Color.FromRgb(0x3E, 0x9B, 0xFF), PenColor(chevron));
        Assert.Equal(1.8, chevron.Pen.Thickness);
        Assert.Equal(PenLineCap.Round, chevron.Pen.StartLineCap);
        Assert.Equal(PenLineCap.Round, chevron.Pen.EndLineCap);
        Assert.Equal(PenLineJoin.Round, chevron.Pen.LineJoin);

        PathFigure figure = Figure(chevron);
        Assert.Equal(new Point(5, 6.5), figure.StartPoint);
        Assert.False(figure.IsClosed);
        Assert.False(figure.IsFilled);

        Assert.Equal(2, figure.Segments.Count);
        var first = (LineSegment)figure.Segments[0];
        var second = (LineSegment)figure.Segments[1];
        Assert.Equal(new Point(8, 9.8), first.Point);
        Assert.Equal(new Point(11, 6.5), second.Point);
        Assert.True(first.IsStroked);
        Assert.True(second.IsStroked);
    }

    // ---------------------------------------------------------------------
    // Direct Arc / PointOnCircle tests via the internal seam. The production
    // call sites only ever pass sweepDeg: 90, so the isLargeArc /
    // sweepDirection boundary flags never flip observably through the glyphs.
    // Exercising Arc directly with large and negative sweeps kills those
    // boundary-flag mutants, and driving PointOnCircle across the four
    // quadrants pins the trig conversion at :203-204.
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(0, 14.2, 8.0)]    // 3 o'clock
    [InlineData(90, 8.0, 14.2)]   // 6 o'clock (WPF y grows downward)
    [InlineData(-90, 8.0, 1.8)]   // 12 o'clock
    [InlineData(180, 1.8, 8.0)]   // 9 o'clock
    public void PointOnCircle_PlacesThePointAtTheAngleClockwiseFrom3OClock(double degrees, double x, double y)
    {
        Point point = TrayIconImageFactory.PointOnCircle(new Point(8, 8), 6.2, degrees);

        Assert.Equal(x, point.X, 3);
        Assert.Equal(y, point.Y, 3);
    }

    [Fact]
    public void Arc_RunsFromStartAngleToStartPlusSweep()
    {
        var geometry = (PathGeometry)TrayIconImageFactory.Arc(new Point(8, 8), 6.2, -90, 90);
        PathFigure figure = geometry.Figures[0];

        Assert.False(figure.IsClosed);
        Assert.False(figure.IsFilled);
        Assert.Equal(8.0, figure.StartPoint.X, 3);   // starts at -90 (12 o'clock)
        Assert.Equal(1.8, figure.StartPoint.Y, 3);

        var segment = (ArcSegment)figure.Segments[0];
        Assert.Equal(14.2, segment.Point.X, 3);      // ends at 0 (3 o'clock)
        Assert.Equal(8.0, segment.Point.Y, 3);
        Assert.Equal(new Size(6.2, 6.2), segment.Size);
        Assert.Equal(0, segment.RotationAngle);
        Assert.True(segment.IsStroked);
    }

    [Theory]
    // sweepDeg, expected isLargeArc (|sweep| > 180), expected direction (sweep >= 0 ? CW : CCW)
    [InlineData(0, false, SweepDirection.Clockwise)]
    [InlineData(90, false, SweepDirection.Clockwise)]
    [InlineData(180, false, SweepDirection.Clockwise)]
    [InlineData(200, true, SweepDirection.Clockwise)]
    [InlineData(-45, false, SweepDirection.Counterclockwise)]
    [InlineData(-200, true, SweepDirection.Counterclockwise)]
    public void Arc_SetsLargeArcAndSweepDirectionFromTheSweep(double sweepDeg, bool isLargeArc, SweepDirection direction)
    {
        var geometry = (PathGeometry)TrayIconImageFactory.Arc(new Point(8, 8), 6.2, 0, sweepDeg);
        var segment = (ArcSegment)geometry.Figures[0].Segments[0];

        Assert.Equal(isLargeArc, segment.IsLargeArc);
        Assert.Equal(direction, segment.SweepDirection);
    }
}
