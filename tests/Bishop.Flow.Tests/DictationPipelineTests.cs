using Bishop.Flow.Audio;
using Bishop.Flow.Injection;
using Bishop.Flow.Input;
using Bishop.Flow.Pipeline;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests;

public class DictationPipelineTests
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int VK_RWIN = 0x5C;

    [Fact]
    public void PttPressed_WhenTranscriptionReady_StartsCapture()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = true };
        var pipeline = new DictationPipeline(capture, transcription, new FakeInjector());
        var hook = new PushToTalkHook();
        pipeline.Attach(hook);

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.Equal(1, capture.StartCount);
    }

    [Fact]
    public void PttPressed_WhenTranscriptionNotReady_DoesNotStartCapture()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = false };
        var pipeline = new DictationPipeline(capture, transcription, new FakeInjector());
        var hook = new PushToTalkHook();
        pipeline.Attach(hook);

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.Equal(0, capture.StartCount);
    }

    [Fact]
    public void PttReleased_StopsCapture()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = true };
        var pipeline = new DictationPipeline(capture, transcription, new FakeInjector());
        var hook = new PushToTalkHook();
        pipeline.Attach(hook);

        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);
        hook.ProcessKey(WM_KEYUP, VK_RWIN);

        Assert.Equal(1, capture.StopCount);
    }

    [Fact]
    public async Task ProcessCapture_TranscribesThenInjects()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = true, Result = "hello world" };
        var injector = new FakeInjector();
        var pipeline = new DictationPipeline(capture, transcription, injector);
        byte[] wav = [1, 2, 3];

        await pipeline.ProcessCaptureAsync(wav);

        Assert.Equal(wav, Assert.Single(transcription.Received));
        Assert.Equal("hello world", Assert.Single(injector.Injected));
    }

    [Fact]
    public void CaptureCompleted_DrivesTranscribeAndInject()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = true, Result = "captured text" };
        var injector = new FakeInjector();
        _ = new DictationPipeline(capture, transcription, injector);

        // The fake transcriber completes synchronously, so the fire-and-forget handler runs to
        // completion before the event raise returns.
        capture.RaiseCaptureCompleted([4, 5, 6]);

        Assert.Equal("captured text", Assert.Single(injector.Injected));
    }

    [Fact]
    public void Detach_StopsRespondingToHookEvents()
    {
        var capture = new FakeCapture();
        var transcription = new FakeTranscription { IsReady = true };
        var pipeline = new DictationPipeline(capture, transcription, new FakeInjector());
        var hook = new PushToTalkHook();
        pipeline.Attach(hook);

        pipeline.Detach();
        hook.ProcessKey(WM_KEYDOWN, VK_RWIN);

        Assert.Equal(0, capture.StartCount);
    }

    private sealed class FakeCapture : IAudioCaptureService
    {
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public event EventHandler<byte[]>? CaptureCompleted;

        public void Start() => StartCount++;

        public void Stop() => StopCount++;

        public void RaiseCaptureCompleted(byte[] wav) => CaptureCompleted?.Invoke(this, wav);
    }

    private sealed class FakeTranscription : ITranscriptionService
    {
        public bool IsReady { get; set; }
        public string? Result { get; set; }
        public List<byte[]> Received { get; } = [];

#pragma warning disable CS0067 // ModelReady is part of the seam but not exercised by these tests.
        public event EventHandler? ModelReady;
#pragma warning restore CS0067

        public Task<string?> TranscribeAsync(byte[] wav)
        {
            Received.Add(wav);
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeInjector : ITextInjector
    {
        public List<string?> Injected { get; } = [];

        public void Inject(string? text) => Injected.Add(text);
    }
}
