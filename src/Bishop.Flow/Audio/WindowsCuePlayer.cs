using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Media;
using Serilog;

namespace Bishop.Flow.Audio;

/// <summary>
/// The production <see cref="ICuePlayer"/>: Windows' own speech-recognition sounds,
/// <c>Speech On.wav</c> and <c>Speech Off.wav</c> in <c>%WINDIR%\Media</c>. They're read from there
/// rather than shipped with the app, so there is no asset to source or license. If a Windows version
/// lacks one, that cue is silent and a warning is logged once at startup.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class WindowsCuePlayer : ICuePlayer
{
    private readonly SoundPlayer? _start;
    private readonly SoundPlayer? _stop;

    public WindowsCuePlayer()
    {
        string media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
        _start = Load(Path.Combine(media, "Speech On.wav"));
        _stop = Load(Path.Combine(media, "Speech Off.wav"));
    }

    public void PlayStart() => Play(_start);

    public void PlayStop() => Play(_stop);

    // Loaded up front so Play() never reads the disk: it is called from the capture thread under the
    // tray-state lock and must return at once. SoundPlayer.Play is asynchronous (PlaySound SND_ASYNC);
    // a new cue cuts off one still playing, which is what a quick tap should do.
    private static SoundPlayer? Load(string path)
    {
        try
        {
            var player = new SoundPlayer(path);
            player.Load();
            return player;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Recording sound {Path} could not be loaded; that cue will be silent", path);
            return null;
        }
    }

    private static void Play(SoundPlayer? player)
    {
        if (player is null)
        {
            return;
        }

        try
        {
            player.Play();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Recording sound failed to play");
        }
    }

    public void Dispose()
    {
        _start?.Dispose();
        _stop?.Dispose();
    }
}
