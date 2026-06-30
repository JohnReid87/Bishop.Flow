using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Overlay;

/// <summary>
/// A click-through, never-activating overlay that shows a small pulsing dot near the mouse pointer
/// while dictation is live. Driven by <see cref="TrayIconStateMachine.StateChanged"/>: red while
/// <see cref="TrayIconState.Recording"/>, amber while <see cref="TrayIconState.Processing"/>, and
/// hidden otherwise. Styled <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT</c> and
/// shown with <c>ShowActivated=false</c> so it never steals focus from the dictation target — focus
/// theft would break the <c>SendInput</c> Ctrl+V paste that lands the transcript.
/// </summary>
public partial class RecordingIndicatorWindow : Window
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

    public RecordingIndicatorWindow(TrayIconStateMachine stateMachine)
    {
        _stateMachine = stateMachine;

        InitializeComponent();

        // Realize the HWND up front (without showing) so the extended styles are in place before the
        // dot is ever visible — applying them late would let the first show flash and grab focus.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        ApplyClickThroughStyles();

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

    private void Render(TrayIconState state)
    {
        switch (state)
        {
            case TrayIconState.Recording:
                ShowRecording();
                break;
            case TrayIconState.Processing:
                ShowProcessing();
                break;
            default:
                HideDot();
                break;
        }
    }

    private void ShowRecording()
    {
        // Snap to the cursor now, then follow it (the timer keeps re-positioning each tick).
        EnsureDotVisible(reposition: true);

        // Recording: the steady core dot inside a breathing ring, no orbit arc.
        StopSpin();
        StartRingPulse();
    }

    private void ShowProcessing()
    {
        // Carry on following the cursor through transcription; only re-snap if we somehow reach
        // Processing without the dot already on screen.
        EnsureDotVisible(reposition: Dot.Visibility != Visibility.Visible);

        // Processing: the same core dot with a bright arc sweeping clockwise, no breathing ring.
        StopRingPulse();
        StartSpin();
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

        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(_hwnd, IntPtr.Zero, ParkedCoordinate, ParkedCoordinate, 1, 1, SWP_NOACTIVATE | SWP_NOZORDER);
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

        if (!GetCursorPos(out POINT cursor))
        {
            return;
        }

        IntPtr monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
        double scale = DpiScaleFor(monitor);

        int dot = (int)Math.Round(DotDiameter * scale);
        int win = (int)Math.Round(WindowDiameter * scale);
        int gap = (int)Math.Round(CursorGap * scale);

        // The artwork is centred in the larger window, so its on-screen spot is unchanged: compute
        // the dot's placement exactly as before, then back off by the surrounding pad to get the
        // window origin. The motion stage (ring/arc) then has room to sit around the core dot.
        int pad = (win - dot) / 2;

        RECT work = WorkAreaFor(monitor);
        (int x, int y) = IndicatorPlacement.Compute(
            cursor.X, cursor.Y, gap, dot,
            work.Left, work.Top, work.Right, work.Bottom);

        // Re-assert HWND_TOPMOST on every tick (no SWP_NOZORDER): if another window grabs the
        // foreground and pushes us down the z-order mid-recording, the next ~60Hz reposition
        // raises the dot back into the topmost band, so it self-heals over a normal app window.
        SetWindowPos(_hwnd, HWND_TOPMOST, x - pad, y - pad, win, win, SWP_NOACTIVATE);
    }

    protected override void OnClosed(EventArgs e)
    {
        _followTimer.Stop();
        _stateMachine.StateChanged -= OnStateChanged;
        _hwnd = IntPtr.Zero;
        base.OnClosed(e);
    }

    private void ApplyClickThroughStyles()
    {
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    // Paint the static green visuals once from the shared tray colour source, so the dot, ring, and
    // orbit arc track the same signal green as the tray glyphs.
    private void PaintVisuals()
    {
        Color green = TrayIconImageFactory.ColorFor(TrayIconState.Recording);
        Brush greenBrush = FreezeBrush(green);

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

    private static double DpiScaleFor(IntPtr monitor)
    {
        if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX != 0)
        {
            return dpiX / 96.0;
        }

        return 1.0;
    }

    private static RECT WorkAreaFor(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(monitor, ref info))
        {
            return info.rcWork;
        }

        // The query should not fail for a valid monitor; fall back to the primary screen bounds.
        return new RECT
        {
            Left = 0,
            Top = 0,
            Right = (int)SystemParameters.PrimaryScreenWidth,
            Bottom = (int)SystemParameters.PrimaryScreenHeight,
        };
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}
