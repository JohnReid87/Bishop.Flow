using System.Windows.Media;

namespace Bishop.Flow.Tray;

/// <summary>
/// Maps a <see cref="TrayIconState"/> to the <see cref="ImageSource"/> shown in the tray.
/// Icons are drawn as a solid colour disc so no binary asset files are needed; later
/// cards can swap in designed artwork without touching the state machine.
/// </summary>
public static class TrayIconImageFactory
{
    private static readonly Color Idle = Color.FromRgb(0x9E, 0x9E, 0x9E);       // grey
    private static readonly Color Recording = Color.FromRgb(0xE5, 0x39, 0x35);  // red
    private static readonly Color Processing = Color.FromRgb(0xFF, 0xB3, 0x00); // amber
    private static readonly Color Downloading = Color.FromRgb(0x1E, 0x88, 0xE5);// blue

    // One frozen icon per state, built once at class load. The discs never change, so there's no
    // reason to re-allocate an ImageSource on every state transition.
    private static readonly IReadOnlyDictionary<TrayIconState, ImageSource> Icons =
        Enum.GetValues<TrayIconState>().ToDictionary(state => state, state => CreateDisc(ColorFor(state)));

    /// <summary>Returns a frozen icon for <paramref name="state"/>.</summary>
    public static ImageSource Create(TrayIconState state) =>
        Icons.TryGetValue(state, out var icon) ? icon : Icons[TrayIconState.Idle];

    /// <summary>The disc colour used for <paramref name="state"/>.</summary>
    public static Color ColorFor(TrayIconState state) => state switch
    {
        TrayIconState.Idle => Idle,
        TrayIconState.Recording => Recording,
        TrayIconState.Processing => Processing,
        TrayIconState.Downloading => Downloading,
        _ => Idle,
    };

    private static ImageSource CreateDisc(Color color)
    {
        var geometry = new EllipseGeometry(new System.Windows.Point(8, 8), 7, 7);
        var drawing = new GeometryDrawing(new SolidColorBrush(color), pen: null, geometry);
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
