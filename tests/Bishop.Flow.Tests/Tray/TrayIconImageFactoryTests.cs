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

        color.Should().Be(Color.FromRgb(r, g, b));
    }

    [Fact]
    public void Create_ReturnsFrozenImage()
    {
        ImageSource image = TrayIconImageFactory.Create(TrayIconState.Recording);

        image.IsFrozen.Should().BeTrue();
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

        second.Should().BeSameAs(first);
    }

    [Fact]
    public void Create_ReturnsADistinctImagePerState()
    {
        ImageSource idle = TrayIconImageFactory.Create(TrayIconState.Idle);
        ImageSource recording = TrayIconImageFactory.Create(TrayIconState.Recording);

        recording.Should().NotBeSameAs(idle);
    }

    [Fact]
    public void Create_ReturnsTheFirstAnimationFrame()
    {
        ImageSource resting = TrayIconImageFactory.Create(TrayIconState.Processing);
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Processing);

        resting.Should().BeSameAs(frames[0]);
    }

    [Theory]
    [InlineData(TrayIconState.Recording)]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void CreateFrames_AnimatedStatesHaveMultipleFrozenFrames(TrayIconState state)
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(state);

        (frames.Count > 1).Should().BeTrue();
        TrayIconImageFactory.IsAnimated(state).Should().BeTrue();
        frames.Should().OnlyContain(frame => frame.IsFrozen);
    }

    [Fact]
    public void CreateFrames_IdleIsASingleStaticFrame()
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Idle);

        frames.Should().ContainSingle();
        TrayIconImageFactory.IsAnimated(TrayIconState.Idle).Should().BeFalse();
    }

    [Fact]
    public void CreateFrames_ReturnsTheSameCachedListPerState()
    {
        IReadOnlyList<ImageSource> first = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);
        IReadOnlyList<ImageSource> second = TrayIconImageFactory.CreateFrames(TrayIconState.Recording);

        second.Should().BeSameAs(first);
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

        backdrop.Pen.Should().BeNull();
        FillColor(backdrop).Should().Be(Colors.Transparent);
        ((RectangleGeometry)backdrop.Geometry).Rect.Should().Be(new Rect(0, 0, 16, 16));
    }

    [Theory]
    [InlineData(false, 0xE6, 0x00, 0xFF, 0x41)] // dark taskbar: light ink, signal green
    [InlineData(true, 0x1F, 0x00, 0xA8, 0x2B)]  // light taskbar: dark ink, deeper green
    public void Idle_IsTheBrandMark_InkedForTheTaskbar(bool lightTaskbar, byte ink, byte arcR, byte arcG, byte arcB)
    {
        IReadOnlyList<ImageSource> frames = TrayIconImageFactory.CreateFrames(TrayIconState.Idle, lightTaskbar);
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(frames.Should().ContainSingle().Subject);

        // Backdrop, the "b" (stem and bowl), and the sound arc.
        glyphs.Count.Should().Be(4);
        GeometryDrawing stem = glyphs[1], bowl = glyphs[2], arc = glyphs[3];
        stem.Geometry.Should().BeOfType<LineGeometry>();
        Ellipse(bowl).Center.Should().Be(new Point(7.2, 10));
        new[] { stem, bowl }.Should().OnlyContain(g => g.Brush == null && PenColor(g) == Color.FromRgb(ink, ink, ink));
        arc.Brush.Should().BeNull();
        PenColor(arc).Should().Be(Color.FromRgb(arcR, arcG, arcB));
    }

    [Fact]
    public void CreateFrames_ALightTaskbarOnlyChangesTheIdleGlyph()
    {
        TrayIconImageFactory.CreateFrames(TrayIconState.Recording, lightTaskbar: true)
            .Should().BeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Recording));
        TrayIconImageFactory.CreateFrames(TrayIconState.Idle, lightTaskbar: true)
            .Should().NotBeSameAs(TrayIconImageFactory.CreateFrames(TrayIconState.Idle));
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

        glyphs.Count.Should().Be(3);

        GeometryDrawing halo = glyphs[1];
        Ellipse(halo).RadiusX.Should().BeApproximately(haloRadius, 1e-3);
        halo.Pen.Thickness.Should().Be(2.0);
        Color color = PenColor(halo);
        color.A.Should().Be(haloAlpha);
        color.R.Should().Be(0x00);
        color.G.Should().Be(0xFF);
        color.B.Should().Be(0x41);

        GeometryDrawing disc = glyphs[2];
        disc.Pen.Should().BeNull();
        FillColor(disc).Should().Be(Color.FromRgb(0x00, 0xFF, 0x41));
        Ellipse(disc).Center.Should().Be(new Point(8, 8));
        Ellipse(disc).RadiusX.Should().BeApproximately(5.2, 1e-3);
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

        glyphs.Count.Should().Be(3);
        Point start = Figure(glyphs[2]).StartPoint;
        start.X.Should().BeApproximately(startX, 1e-3);
        start.Y.Should().BeApproximately(startY, 1e-3);
    }

    [Fact]
    public void Processing_HasAFaintGreenTrackRingUnderAGreenArc()
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.Create(TrayIconState.Processing));

        GeometryDrawing track = glyphs[1];
        PenColor(track).Should().Be(Color.FromArgb(0x29, 0x00, 0xFF, 0x41));
        track.Pen.Thickness.Should().Be(1.5);
        Ellipse(track).RadiusX.Should().BeApproximately(6.2, 1e-3);

        GeometryDrawing arc = glyphs[2];
        PenColor(arc).Should().Be(Color.FromRgb(0x00, 0xFF, 0x41));
        arc.Pen.Thickness.Should().Be(2.0);
    }

    [Theory]
    [InlineData(TrayIconState.Processing)]
    [InlineData(TrayIconState.Downloading)]
    public void AnimatedArc_IsStrokedWithRoundLineCaps(TrayIconState state)
    {
        Pen pen = Glyphs(TrayIconImageFactory.Create(state))[2].Pen;

        pen.StartLineCap.Should().Be(PenLineCap.Round);
        pen.EndLineCap.Should().Be(PenLineCap.Round);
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

        glyphs.Count.Should().Be(4);
        Point start = Figure(glyphs[2]).StartPoint;
        start.X.Should().BeApproximately(startX, 1e-3);
        start.Y.Should().BeApproximately(startY, 1e-3);
    }

    [Fact]
    public void Downloading_HasBlueTrackAndArc()
    {
        IReadOnlyList<GeometryDrawing> glyphs = Glyphs(TrayIconImageFactory.Create(TrayIconState.Downloading));

        glyphs.Count.Should().Be(4);

        GeometryDrawing track = glyphs[1];
        PenColor(track).Should().Be(Color.FromArgb(0x2E, 0x3E, 0x9B, 0xFF));
        track.Pen.Thickness.Should().Be(1.5);

        GeometryDrawing arc = glyphs[2];
        PenColor(arc).Should().Be(Color.FromRgb(0x3E, 0x9B, 0xFF));
        arc.Pen.Thickness.Should().Be(1.8);
    }

    [Fact]
    public void Downloading_CentreChevronIsAnOpenBlueVWithRoundJoins()
    {
        GeometryDrawing chevron = Glyphs(TrayIconImageFactory.Create(TrayIconState.Downloading))[3];

        chevron.Brush.Should().BeNull();
        PenColor(chevron).Should().Be(Color.FromRgb(0x3E, 0x9B, 0xFF));
        chevron.Pen.Thickness.Should().Be(1.8);
        chevron.Pen.StartLineCap.Should().Be(PenLineCap.Round);
        chevron.Pen.EndLineCap.Should().Be(PenLineCap.Round);
        chevron.Pen.LineJoin.Should().Be(PenLineJoin.Round);

        PathFigure figure = Figure(chevron);
        figure.StartPoint.Should().Be(new Point(5, 6.5));
        figure.IsClosed.Should().BeFalse();
        figure.IsFilled.Should().BeFalse();

        figure.Segments.Count.Should().Be(2);
        var first = (LineSegment)figure.Segments[0];
        var second = (LineSegment)figure.Segments[1];
        first.Point.Should().Be(new Point(8, 9.8));
        second.Point.Should().Be(new Point(11, 6.5));
        first.IsStroked.Should().BeTrue();
        second.IsStroked.Should().BeTrue();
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

        point.X.Should().BeApproximately(x, 1e-3);
        point.Y.Should().BeApproximately(y, 1e-3);
    }

    [Fact]
    public void Arc_RunsFromStartAngleToStartPlusSweep()
    {
        var geometry = (PathGeometry)TrayIconImageFactory.Arc(new Point(8, 8), 6.2, -90, 90);
        PathFigure figure = geometry.Figures[0];

        figure.IsClosed.Should().BeFalse();
        figure.IsFilled.Should().BeFalse();
        figure.StartPoint.X.Should().BeApproximately(8.0, 1e-3);   // starts at -90 (12 o'clock)
        figure.StartPoint.Y.Should().BeApproximately(1.8, 1e-3);

        var segment = (ArcSegment)figure.Segments[0];
        segment.Point.X.Should().BeApproximately(14.2, 1e-3);      // ends at 0 (3 o'clock)
        segment.Point.Y.Should().BeApproximately(8.0, 1e-3);
        segment.Size.Should().Be(new Size(6.2, 6.2));
        segment.RotationAngle.Should().Be(0);
        segment.IsStroked.Should().BeTrue();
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

        segment.IsLargeArc.Should().Be(isLargeArc);
        segment.SweepDirection.Should().Be(direction);
    }
}
