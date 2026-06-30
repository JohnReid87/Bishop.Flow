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
    // Logical (96-DPI) geometry, scaled to physical pixels against the cursor's monitor at show time.
    private const int DotDiameter = 14;
    private const int CursorGap = 2;

    // Where the window sits while idle: a 1px surface parked far off any monitor, so nothing shows.
    private const int ParkedCoordinate = -10000;

    // ~60Hz poll: at this cadence the dot stays glued to the cursor with no perceptible lag.
    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(16);

    private readonly TrayIconStateMachine _stateMachine;
    private readonly Storyboard _pulse;
    private readonly DispatcherTimer _followTimer;

    private IntPtr _hwnd;
    private bool _pulsing;

    public RecordingIndicatorWindow(TrayIconStateMachine stateMachine)
    {
        _stateMachine = stateMachine;

        InitializeComponent();

        // Realize the HWND up front (without showing) so the extended styles are in place before the
        // dot is ever visible — applying them late would let the first show flash and grab focus.
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        ApplyClickThroughStyles();

        _pulse = BuildPulse();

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
                // Snap to the cursor now, then follow it (the timer keeps re-positioning each tick).
                ShowDot(state, reposition: true);
                break;
            case TrayIconState.Processing:
                // Carry on following the cursor through transcription; only re-snap if we somehow
                // reach Processing without a dot already on screen.
                ShowDot(state, reposition: Dot.Visibility != Visibility.Visible);
                break;
            default:
                HideDot();
                break;
        }
    }

    private void ShowDot(TrayIconState state, bool reposition)
    {
        Dot.Fill = BrushFor(state);
        Dot.Visibility = Visibility.Visible;

        if (reposition)
        {
            PositionAtCursor();
        }

        // Follow the cursor while the dot is up. Idempotent: re-entering ShowDot for Processing
        // leaves an already-running timer alone.
        _followTimer.Start();

        if (!_pulsing)
        {
            _pulse.Begin(Dot, isControllable: true);
            _pulsing = true;
        }
    }

    private void HideDot()
    {
        // Stop polling (not just hide) so there's no lingering GetCursorPos work at idle; the dot
        // freezes wherever it last sat.
        _followTimer.Stop();

        if (_pulsing)
        {
            _pulse.Stop(Dot);
            _pulsing = false;
        }

        Dot.Visibility = Visibility.Collapsed;

        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(_hwnd, IntPtr.Zero, ParkedCoordinate, ParkedCoordinate, 1, 1, SWP_NOACTIVATE | SWP_NOZORDER);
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

        int size = (int)Math.Round(DotDiameter * scale);
        int gap = (int)Math.Round(CursorGap * scale);

        RECT work = WorkAreaFor(monitor);
        (int x, int y) = IndicatorPlacement.Compute(
            cursor.X, cursor.Y, gap, size,
            work.Left, work.Top, work.Right, work.Bottom);

        // Re-assert HWND_TOPMOST on every tick (no SWP_NOZORDER): if another window grabs the
        // foreground and pushes us down the z-order mid-recording, the next ~60Hz reposition
        // raises the dot back into the topmost band, so it self-heals over a normal app window.
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, size, size, SWP_NOACTIVATE);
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

    private Storyboard BuildPulse()
    {
        var fade = new DoubleAnimation
        {
            From = 1.0,
            To = 0.3,
            Duration = new Duration(TimeSpan.FromMilliseconds(600)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        };
        Storyboard.SetTarget(fade, Dot);
        Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));

        var storyboard = new Storyboard();
        storyboard.Children.Add(fade);
        return storyboard;
    }

    // One frozen brush per state, built once at class load from the shared tray colour source.
    // The dot's fill is constant per state, so there's no reason to re-allocate on every ShowDot.
    private static readonly IReadOnlyDictionary<TrayIconState, Brush> Brushes =
        Enum.GetValues<TrayIconState>().ToDictionary(state => state, state => FreezeBrush(TrayIconImageFactory.ColorFor(state)));

    private static Brush FreezeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush BrushFor(TrayIconState state) =>
        Brushes.TryGetValue(state, out var brush) ? brush : Brushes[TrayIconState.Idle];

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
