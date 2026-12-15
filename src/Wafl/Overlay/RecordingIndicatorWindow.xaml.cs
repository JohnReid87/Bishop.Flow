using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wafl.Tray;

namespace Wafl.Overlay;

/// <summary>
/// A click-through, never-activating overlay that shows a small pulsing dot near the mouse pointer
/// while dictation is live. Driven by <see cref="TrayIconStateMachine.StateChanged"/>: red while
/// <see cref="TrayIconState.Recording"/>, amber while <see cref="TrayIconState.Processing"/>, and
/// hidden otherwise. While a recording has heard no speech yet (<see cref="SetNotHearing"/>), the dot
/// and a still ring turn grey and a "can't hear you" label appears beside them. Styled <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT</c> and
/// shown with <c>ShowActivated=false</c> so it never steals focus from the dictation target — focus
/// theft would break the <c>SendInput</c> Ctrl+V paste that lands the transcript.
/// </summary>
// Animation/timer/visibility view-glue against a live HWND, with all pure logic already extracted —
// no extractable branch logic remains. Excluded from coverage like the other window-bound shells.
[ExcludeFromCodeCoverage]
internal partial class RecordingIndicatorWindow : Window
{
    // Logical (96-DPI) geometry. The core dot's centre is placed as if it were this size, so the
    // indicator keeps the exact on-screen spot (up-left of the cursor) it has always had — even
    // though the visible artwork is now a small dot inside a 28px ring.
    private const int DotDiameter = 14;

    // The window is sized to the full motion stage so the ring/orbit arc never clip at the edge;
    // the artwork is centred within it and the surface is offset so the centre keeps its old spot.
    private const int WindowDiameter = 40;
    private const int CursorGap = 2;

    // Where the window sits while idle: a 1px surface parked far off any monitor, so nothing shows.
    private const int ParkedCoordinate = -10000;

    // ~60Hz poll: at this cadence the dot stays glued to the cursor with no perceptible lag.
    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(16);

    private readonly TrayIconStateMachine _stateMachine;
    // Animated directly via BeginAnimation on the target transform/element rather than through a
    // Storyboard: a Storyboard begun on the window does not resolve animations that target a child
    // transform (ScaleTransform/RotateTransform), so those motions silently never ran.
    private readonly DoubleAnimation _ringSwell;
    private readonly DoubleAnimation _ringFade;
    private readonly DoubleAnimation _spinRotate;
    private readonly DispatcherTimer _followTimer;

    private IntPtr _hwnd;
    private bool _ringPulsing;
    private bool _spinning;

    // The capture service's can't-hear-you flag, combined with the tray state on each render.
    private bool _notHearing;

    // Logical width of the label, measured once on first show (its text never changes).
    private double _labelWidth;

    private Brush _greenBrush = Brushes.Transparent;
    private Brush _greyBrush = Brushes.Transparent;

    internal RecordingIndicatorWindow(TrayIconStateMachine stateMachine)
    {
        _stateMachine = stateMachine;

        InitializeComponent();

        // Realize the HWND up front (without showing) so the extended styles are in place before the
        // dot is ever visible — applying them late would let the first show flash and grab focus.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        OverlayNativeMethods.ApplyClickThroughStyles(_hwnd);

        PaintVisuals();

        _ringSwell = BuildRingSwell();
        _ringFade = BuildRingFade();
        _spinRotate = BuildSpinRotate();

        // Runs only while the dot is shown (Recording/Processing); each tick re-snaps to the cursor.
        _followTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = FollowInterval };
        _followTimer.Tick += (_, _) => PositionAtCursor();

        // Parked off-screen and empty (the dot is Collapsed), so this realizes a topmost, no-activate
        // surface we later move into place rather than showing/hiding the window each time.
        Show();

        _stateMachine.StateChanged += OnStateChanged;
    }

    private void OnStateChanged(object? sender, TrayIconState state)
    {
        // Transitions can be raised off the UI thread (transcription runs async), so marshal back.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Render(state));
            return;
        }

        Render(state);
    }

    private void Render(TrayIconState state) => Apply(OverlayMotion.For(state, _notHearing));

    /// <summary>
    /// Shows or clears the can't-hear-you warning. Raised from the capture thread, so marshalled back;
    /// only takes effect while recording.
    /// </summary>
    public void SetNotHearing(bool notHearing)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => SetNotHearing(notHearing));
            return;
        }

        _notHearing = notHearing;
        Render(_stateMachine.Current);
    }

    private void Apply(OverlayMotion motion)
    {
        if (!motion.ShowDot)
        {
            HideDot();
            return;
        }

        // Recording always re-snaps to the cursor; Processing carries on following and only re-snaps
        // if the dot somehow isn't already on screen. The breathing-ring motion marks the Recording
        // case, so it doubles as the "always reposition" flag.
        EnsureDotVisible(reposition: motion.BreatheRing || Dot.Visibility != Visibility.Visible);

        if (motion.BreatheRing)
        {
            StartRingPulse();
        }
        else
        {
            StopRingPulse();
        }

        if (motion.SpinArc)
        {
            StartSpin();
        }
        else
        {
            StopSpin();
        }

        ShowNotHearing(motion.NotHearing);
    }

    // Grey and still means "nothing's coming in"; the label says so in words. Repositions straight
    // away so the window widens (or shrinks back) on this frame, not the next follow tick.
    private void ShowNotHearing(bool notHearing)
    {
        Brush brush = notHearing ? _greyBrush : _greenBrush;
        Dot.Fill = brush;
        RecordingRing.Stroke = brush;
        if (notHearing)
        {
            RecordingRing.Visibility = Visibility.Visible;
        }

        Visibility label = notHearing ? Visibility.Visible : Visibility.Collapsed;
        if (NotHearingLabel.Visibility != label)
        {
            NotHearingLabel.Visibility = label;
            PositionAtCursor();
        }
    }

    private void EnsureDotVisible(bool reposition)
    {
        Dot.Visibility = Visibility.Visible;

        if (reposition)
        {
            PositionAtCursor();
        }

        // Follow the cursor while the dot is up. Idempotent: re-entering for Processing leaves an
        // already-running timer alone.
        _followTimer.Start();
    }

    private void HideDot()
    {
        // Stop polling (not just hide) so there's no lingering GetCursorPos work at idle; the dot
        // freezes wherever it last sat.
        _followTimer.Stop();

        StopRingPulse();
        StopSpin();

        Dot.Visibility = Visibility.Collapsed;

        OverlayNativeMethods.ParkOffScreen(_hwnd, ParkedCoordinate);
    }

    private void StartRingPulse()
    {
        if (!_ringPulsing)
        {
            RecordingRing.Visibility = Visibility.Visible;
            RingScale.BeginAnimation(ScaleTransform.ScaleXProperty, _ringSwell);
            RingScale.BeginAnimation(ScaleTransform.ScaleYProperty, _ringSwell);
            RecordingRing.BeginAnimation(OpacityProperty, _ringFade);
            _ringPulsing = true;
        }
    }

    private void StopRingPulse()
    {
        if (_ringPulsing)
        {
            // Hand the property back to its base value (scale 1, opacity 1) by clearing the animation.
            RingScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RingScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RecordingRing.BeginAnimation(OpacityProperty, null);
            _ringPulsing = false;
        }

        RecordingRing.Visibility = Visibility.Collapsed;
    }

    private void StartSpin()
    {
        if (!_spinning)
        {
            Spinner.Visibility = Visibility.Visible;
            ArcRotate.BeginAnimation(RotateTransform.AngleProperty, _spinRotate);
            _spinning = true;
        }
    }

    private void StopSpin()
    {
        if (_spinning)
        {
            ArcRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            _spinning = false;
        }

        Spinner.Visibility = Visibility.Collapsed;
    }

    private void PositionAtCursor()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!OverlayNativeMethods.TryGetCursorPosition(out int cursorX, out int cursorY))
        {
            return;
        }

        IntPtr monitor = OverlayNativeMethods.MonitorForPoint(cursorX, cursorY);
        double scale = OverlayNativeMethods.DpiScaleFor(monitor);
        (int left, int top, int right, int bottom) = OverlayNativeMethods.WorkAreaFor(monitor);

        // The artwork is centred in the larger window, so its on-screen spot is unchanged: the dot's
        // placement is computed exactly as before, then backed off by the surrounding pad so the
        // motion stage (ring/arc) has room to sit around the core dot. See OverlayMetrics.
        OverlayMetrics.WindowRect rect = OverlayMetrics.Compute(
            cursorX, cursorY, scale,
            DotDiameter, WindowDiameter, CursorGap,
            left, top, right, bottom);

        // Re-assert HWND_TOPMOST on every tick: if another window grabs the foreground and pushes us
        // down the z-order mid-recording, the next ~60Hz reposition raises the dot back into the
        // topmost band, so it self-heals over a normal app window.
        if (NotHearingLabel.Visibility != Visibility.Visible)
        {
            OverlayNativeMethods.PlaceTopmost(_hwnd, rect.X, rect.Y, rect.Size);
            return;
        }

        OverlayMetrics.LabelledRect wide = OverlayMetrics.WithLabel(
            rect, (int)Math.Ceiling(LabelWidth() * scale), left);
        System.Windows.Controls.Grid.SetColumn(NotHearingLabel, wide.LabelOnLeft ? 0 : 2);
        OverlayNativeMethods.PlaceTopmost(_hwnd, wide.X, wide.Y, wide.Width, wide.Height);
    }

    private double LabelWidth()
    {
        if (_labelWidth == 0)
        {
            NotHearingLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _labelWidth = NotHearingLabel.DesiredSize.Width;
        }

        return _labelWidth;
    }

    protected override void OnClosed(EventArgs e)
    {
        _followTimer.Stop();
        _stateMachine.StateChanged -= OnStateChanged;
        _hwnd = IntPtr.Zero;
        base.OnClosed(e);
    }

    // Paint the static green visuals once from the shared tray colour source, so the dot, ring, and
    // orbit arc track the same signal green as the tray glyphs.
    private void PaintVisuals()
    {
        Color green = TrayIconImageFactory.ColorFor(TrayIconState.Recording);
        Brush greenBrush = FreezeBrush(green);
        _greenBrush = greenBrush;
        _greyBrush = FreezeBrush(Color.FromRgb(0x9E, 0x9E, 0x9E));

        Dot.Fill = greenBrush;
        RecordingRing.Stroke = greenBrush;
        Arc.Stroke = greenBrush;

        // The full spinner track is a faint ghost of the same green; the bright arc orbits over it.
        SpinnerTrack.Stroke = FreezeBrush(Color.FromArgb(0x33, green.R, green.G, green.B));
    }

    // Breathe the ring in place — a gentle swell (0.88 <-> 1.12), sine-eased so it slows at each
    // extreme. One instance drives both ScaleX and ScaleY. Pairs with the opacity pulse below.
    private static DoubleAnimation BuildRingSwell() => new()
    {
        From = 0.88,
        To = 1.12,
        Duration = new Duration(TimeSpan.FromMilliseconds(900)),
        AutoReverse = true,
        RepeatBehavior = RepeatBehavior.Forever,
        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
    };

    // A clear opacity pulse (1.0 <-> 0.3) that carries the Recording motion even when the small
    // scale swell is subtle. This is the Recording counterpart to Processing's sweeping arc.
    private static DoubleAnimation BuildRingFade() => new()
    {
        From = 1.0,
        To = 0.3,
        Duration = new Duration(TimeSpan.FromMilliseconds(900)),
        AutoReverse = true,
        RepeatBehavior = RepeatBehavior.Forever,
        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
    };

    // Linear sweep (no easing) so the orbit arc rotates at a steady rate.
    private static DoubleAnimation BuildSpinRotate() => new()
    {
        From = 0.0,
        To = 360.0,
        Duration = new Duration(TimeSpan.FromMilliseconds(850)),
        RepeatBehavior = RepeatBehavior.Forever,
    };

    private static Brush FreezeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
