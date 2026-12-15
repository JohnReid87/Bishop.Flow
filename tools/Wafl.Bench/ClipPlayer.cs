using NAudio.Wave;

namespace Wafl.Bench;

/// <summary>Plays a WAV in the background from the start, and again on <see cref="Replay"/>.</summary>
internal sealed class ClipPlayer : IDisposable
{
    private readonly WaveFileReader _reader;
    private readonly WaveOutEvent _output = new();

    public ClipPlayer(byte[] wav)
    {
        _reader = new WaveFileReader(new MemoryStream(wav));
        _output.Init(_reader);
        _output.Play();
    }

    public void Replay()
    {
        _output.Stop();
        _reader.Position = 0;
        _output.Play();
    }

    public void Dispose()
    {
        _output.Dispose();
        _reader.Dispose();
    }
}
