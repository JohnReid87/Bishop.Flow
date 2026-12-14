using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Transcription;
using Bishop.Flow.Tray;
using Whisper.net;

namespace Bishop.Flow.Tests.Transcription;

public class WhisperTranscriptionServiceTests
{
    // A small, quantized Whisper model as a fixture — no longer in the catalogue, but the service
    // handles any WhisperModel, and these tests never download real weights.
    private static readonly WhisperModel TestModel = new(
        "small.en", "Whisper Small", Whisper.net.Ggml.GgmlType.SmallEn, "ggml-small.en-q5_1.bin", 182_000_000,
        Whisper.net.Ggml.QuantizationType.Q5_1);

    [Fact]
    public async Task WarmUpAsync_CorruptModelFile_RaisesModelLoadFailedAndStaysNotReady()
    {
        // A truncated/corrupt model on disk must surface as a logged failure + event rather than a
        // silently faulted warm-up task that leaves PTT inert (card 36).
        string root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root, root);
        paths.EnsureDirectoriesExist();
        File.WriteAllBytes(
            Path.Combine(paths.ModelsDirectory, TestModel.FileName),
            new byte[] { 0x00, 0x01, 0x02, 0x03 }); // not a valid GGML model — FromPath throws.

        // The warm-up path is exercised through the narrow IStatusReporter seam — no TrayIconStateMachine
        // (or any tray machinery) needs constructing to test the service (card 68).
        var status = new RecordingStatusReporter();
        var service = new WhisperTranscriptionService(status, paths, TestModel);
        bool loadFailed = false;
        service.ModelLoadFailed += (_, _) => loadFailed = true;

        try
        {
            await service.WarmUpAsync();

            loadFailed.Should().BeTrue();
            service.IsReady.Should().BeFalse();
            // A failed load resets the tray to Idle via the reporter rather than naming the state machine.
            status.Reported.Should().Contain(TrayIconState.Idle);
        }
        finally
        {
            service.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BackendResolved_BeforeWarmUp_IsNotComplete()
    {
        // The settings window keys "Detecting…" off the resolved-backend task still being pending, so
        // it must start incomplete before warm-up runs.
        var service = NewService();
        try
        {
            service.BackendResolved.IsCompleted.Should().BeFalse();
        }
        finally
        {
            service.Dispose();
        }
    }

    [Fact]
    public async Task WarmUpAsync_CorruptModelFile_FaultsBackendResolved()
    {
        // A failed load leaves no backend to report; the resolved-backend task faults so an observer
        // (the settings window) shows "Unavailable" rather than hanging on "Detecting…".
        string root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root, root);
        paths.EnsureDirectoriesExist();
        File.WriteAllBytes(
            Path.Combine(paths.ModelsDirectory, TestModel.FileName),
            new byte[] { 0x00, 0x01, 0x02, 0x03 }); // not a valid GGML model — FromPath throws.

        var service = new WhisperTranscriptionService(new RecordingStatusReporter(), paths, TestModel);

        try
        {
            await service.WarmUpAsync();

            service.BackendResolved.IsFaulted.Should().BeTrue();
            // Touch the fault so the task's exception is observed, not left to surface later as an
            // unobserved-task-exception during finalization.
            service.BackendResolved.Exception.Should().NotBeNull();
        }
        finally
        {
            service.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveModelPath_SitsUnderModelsDirectoryWithModelFileName()
    {
        var paths = new AppPaths(Path.Combine(Path.GetTempPath(), "roaming"), Path.Combine(Path.GetTempPath(), "local"));

        string modelPath = WhisperTranscriptionService.ResolveModelPath(paths, TestModel);

        Path.GetFileName(modelPath).Should().Be(TestModel.FileName);
        Path.GetDirectoryName(modelPath).Should().Be(paths.ModelsDirectory);
    }

    [Fact]
    public void CombineSegments_ConcatenatesAndTrims()
    {
        // Whisper emits segments with leading spaces; concatenation then trim restores spacing.
        string[] segments = [" Hello", " there", " world."];

        string transcript = WhisperTranscriptionService.CombineSegments(segments);

        transcript.Should().Be("Hello there world.");
    }

    [Fact]
    public void CombineSegments_NoSegments_IsEmpty()
    {
        WhisperTranscriptionService.CombineSegments([]).Should().Be(string.Empty);
    }

    [Theory]
    [InlineData(". so anyway I was thinking", "so anyway I was thinking")] // stray leading full stop
    [InlineData("... and then", "and then")] // leading ellipsis written as three dots
    [InlineData("… and then", "and then")] // leading ellipsis as a single glyph
    [InlineData(", well", "well")] // leading comma
    [InlineData(".,  . hello", "hello")] // mixed run of punctuation and whitespace
    [InlineData("- Hello there", "Hello there")] // subtitle-style speaker-turn dash
    [InlineData(" – Hello there", "Hello there")] // en dash
    [InlineData("— Hello there", "Hello there")] // em dash
    [InlineData(" . - so anyway", "so anyway")] // dash mixed into a leading punctuation run
    public void CombineSegments_StripsLeadingSentencePunctuation(string segment, string expected)
    {
        WhisperTranscriptionService.CombineSegments([segment]).Should().Be(expected);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData("…")]
    [InlineData("  .,  ")]
    [InlineData(" -")]
    [InlineData("- ")]
    public void CombineSegments_OnlyPunctuation_CollapsesToEmpty(string segment)
    {
        WhisperTranscriptionService.CombineSegments([segment]).Should().Be(string.Empty);
    }

    [Theory]
    [InlineData(" £5 please", "£5 please")] // currency symbol is intentional
    [InlineData(" #hashtag", "#hashtag")] // hash is intentional
    [InlineData(" \"quoted\"", "\"quoted\"")] // opening quote is intentional
    [InlineData(" 42 down", "42 down")] // leading digit is intentional
    [InlineData(" -5 degrees", "-5 degrees")] // a dash attached to a number is a minus sign
    [InlineData("-ish, roughly", "-ish, roughly")] // a dash attached to a word is kept
    public void CombineSegments_LeadingSymbolOrAlphanumeric_IsUnchanged(string segment, string expected)
    {
        WhisperTranscriptionService.CombineSegments([segment]).Should().Be(expected);
    }

    [Fact]
    public async Task CopyWithProgressAsync_CopiesAllBytesAndReportsRunningTotal()
    {
        byte[] payload = new byte[200_000]; // Larger than the 81,920-byte buffer, so it spans multiple reads.
        for (int i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 256);
        }

        using var source = new MemoryStream(payload, writable: false);
        using var destination = new MemoryStream();
        // A synchronous IProgress (not Progress<T>) so reports land in order during the copy, not posted later.
        var progress = new CapturingProgress();

        await WhisperTranscriptionService.CopyWithProgressAsync(source, destination, progress);

        destination.ToArray().Should().Equal(payload);
        progress.Reports.Should().NotBeEmpty();
        progress.Reports[^1].Should().Be(payload.Length);
        progress.Reports.SequenceEqual(progress.Reports.OrderBy(value => value))
            .Should().BeTrue("Reported totals must be monotonic.");
    }

    [Fact]
    public async Task CopyWithProgressAsync_NullProgress_StillCopies()
    {
        byte[] payload = [1, 2, 3, 4, 5];
        using var source = new MemoryStream(payload, writable: false);
        using var destination = new MemoryStream();

        await WhisperTranscriptionService.CopyWithProgressAsync(source, destination, progress: null);

        destination.ToArray().Should().Equal(payload);
    }

    [Fact]
    public void CreateDownloadProgress_ReportsOnPercentAdvanceAndClampsToNinetyNine()
    {
        // The throttle fires DownloadProgressChanged only when the integer percentage advances (or
        // ~500 ms elapses); a fast download mustn't spam the tray. With reports landing within the
        // same millisecond, the percentage threshold is the only thing that lets one through.
        var service = NewService();
        var events = new List<ModelDownloadProgressEventArgs>();
        service.DownloadProgressChanged += (_, e) => events.Add(e);

        long total = TestModel.SizeBytes;

        // Progress<T> captures SynchronizationContext.Current at construction and posts callbacks to
        // it. An inline context runs them synchronously, so the throttling is deterministic to assert.
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        try
        {
            IProgress<long> progress = service.CreateDownloadProgress();

            progress.Report(0); // 0% — the first report always advances past the -1 seed.
            progress.Report(total / 1000); // still 0% (<1% in) — throttled out.
            progress.Report(total / 50); // 2% — advances, fires.
            progress.Report(total); // 100% of bytes clamps to 99% — advances, fires.
            progress.Report(total * 2); // over-reported bytes still clamp to 99% — throttled out.
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            service.Dispose();
        }

        events.Count.Should().Be(3);
        events.Should().AllSatisfy(e => e.ModelId.Should().Be(TestModel.Id));
        events.Should().AllSatisfy(e => e.TotalBytes.Should().Be(total));
        events.ConvertAll(e => e.BytesReceived).Should().Equal(new long[] { 0, total / 50, total });
    }

    [Fact]
    public void CreateDownloadProgress_ZeroTotalSize_StaysAtZeroPercentAndReportsOnce()
    {
        // A model with no known size can't yield a percentage, so the throttle pins percent at 0 and
        // only the first report gets through — guarding the total > 0 branch against a divide-by-zero.
        var model = TestModel with { SizeBytes = 0 };
        var service = new WhisperTranscriptionService(new RecordingStatusReporter(), NewPaths(), model);
        var events = new List<ModelDownloadProgressEventArgs>();
        service.DownloadProgressChanged += (_, e) => events.Add(e);

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        try
        {
            IProgress<long> progress = service.CreateDownloadProgress();

            progress.Report(0);
            progress.Report(1_000);
            progress.Report(2_000);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            service.Dispose();
        }

        events.Should().ContainSingle();
        events[0].BytesReceived.Should().Be(0);
        events[0].TotalBytes.Should().Be(0);
    }

    [Fact]
    public void CreateDownloadProgress_TimeElapsesWithoutPercentAdvance_ReportsExactlyOnThreshold()
    {
        // The throttle's second arm, driven through an injectable clock so timing is exact rather than
        // slept for. With the integer percentage held constant, a report gets through only once the
        // elapsed gap reaches 500 ms — pinning both the >= boundary (a report at exactly 500 ms fires,
        // which a '>' mutant would drop) and the elapsed-gap arithmetic (a report 100 ms after the last
        // one stays throttled, which a '-' -> '+' mutant would let through).
        var service = NewService();
        var events = new List<ModelDownloadProgressEventArgs>();
        service.DownloadProgressChanged += (_, e) => events.Add(e);

        long total = TestModel.SizeBytes;
        long bucketBase = total / 20; // ~5%; the +1-byte offsets below stay inside the same integer percent.

        long clock = 0;
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        try
        {
            IProgress<long> progress = service.CreateDownloadProgress(() => clock);

            clock = 0;
            progress.Report(bucketBase); // percent -1 -> 5: advances, fires.
            clock = 500;
            progress.Report(bucketBase + 1); // same percent, exactly 500 ms on: time arm fires.
            clock = 600;
            progress.Report(bucketBase + 2); // same percent, only 100 ms since the last report: throttled out.
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            service.Dispose();
        }

        events.ConvertAll(e => e.BytesReceived).Should().Equal(new[] { bucketBase, bucketBase + 1 });
    }

    [Fact]
    public async Task WarmUpAsync_AfterDispose_ReturnsWithoutWarmingUp()
    {
        // The _disposed guard at the top of WarmUpAsync must short-circuit a warm-up requested after
        // Dispose: no download is started, no tray transition happens, and the service stays not-ready.
        var status = new RecordingStatusReporter();
        var service = new WhisperTranscriptionService(status, NewPaths(), TestModel);
        bool downloadStarted = false;
        service.DownloadStarted += (_, _) => downloadStarted = true;

        service.Dispose();
        await service.WarmUpAsync();

        service.IsReady.Should().BeFalse();
        downloadStarted.Should().BeFalse();
        status.Reported.Should().NotContain(TrayIconState.Downloading);
    }

    [Theory]
    [InlineData(4, 8, 4)]    // an explicit positive override wins over any detected value
    [InlineData(1, 8, 1)]    // a minimal override is honoured verbatim
    public void ResolveInferenceThreads_PositiveConfigured_UsesTheOverride(
        int configured, int? detected, int expected)
    {
        WhisperTranscriptionService.ResolveInferenceThreads(configured, detected).Should().Be(expected);
    }

    [Fact]
    public void ResolveInferenceThreads_AutoWithDetectedPerformanceCores_UsesTheDetectedCount()
    {
        // 0 is the auto sentinel: resolve to the detected performance-core count (e.g. 8 P-cores on a
        // hybrid chip), not half the logical count and not the full logical count.
        WhisperTranscriptionService.ResolveInferenceThreads(0, 8).Should().Be(8);
    }

    [Theory]
    [InlineData(null)]  // detection failed
    [InlineData(0)]     // detection returned a nonsensical value
    [InlineData(-1)]    // detection returned a nonsensical value
    public void ResolveInferenceThreads_AutoWithoutUsableDetection_FallsBackToProcessorCount(int? detected)
    {
        int expected = Math.Max(1, Environment.ProcessorCount);

        WhisperTranscriptionService.ResolveInferenceThreads(0, detected).Should().Be(expected);
    }

    [Fact]
    public void Dispose_CalledTwice_IsIdempotent()
    {
        // The second Dispose must hit the _disposed guard and return without touching the already-
        // disposed processor/factory/semaphore — and without throwing.
        var service = NewService();

        service.Dispose();
        Exception? second = Record.Exception(service.Dispose);

        second.Should().BeNull();
        service.IsReady.Should().BeFalse();
    }

    [Fact]
    public void Dispose_WithWarmProcessor_DisposesTheProcessor()
    {
        // A warm processor must be disposed so the native WhisperProcessor doesn't leak. No test warms
        // a real GGML model, so the disposal path is reached only through the injected test seam: a fake
        // processor with an observable Disposed flag lets us assert the behaviour without a mock.
        var fake = new FakeWhisperProcessor();
        var service = new WhisperTranscriptionService(
            new RecordingStatusReporter(), NewPaths(), TestModel, fake);

        service.Dispose();

        fake.Disposed.Should().BeTrue();
    }

    private static WhisperTranscriptionService NewService() =>
        new(new RecordingStatusReporter(), NewPaths(), TestModel);

    private static AppPaths NewPaths() =>
        new(Path.Combine(Path.GetTempPath(), "roaming"), Path.Combine(Path.GetTempPath(), "local"));

    // Runs Progress<T> callbacks inline on the reporting thread so the download throttle can be
    // driven synchronously, rather than posted to the thread pool where assertions would race.
    private sealed class InlineSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);

        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }

    private sealed class CapturingProgress : IProgress<long>
    {
        public List<long> Reports { get; } = [];

        public void Report(long value) => Reports.Add(value);
    }

    private sealed class RecordingStatusReporter : IStatusReporter
    {
        public List<TrayIconState> Reported { get; } = [];

        public void Report(TrayIconState state) => Reported.Add(state);
    }

    // Records disposal through an observable flag so the disposal path can be asserted on behaviour
    // rather than a mock call-count. ProcessAsync is unused here — the seam exists to reach Dispose.
    private sealed class FakeWhisperProcessor : IWhisperProcessor
    {
        public bool Disposed { get; private set; }

        public IAsyncEnumerable<SegmentData> ProcessAsync(Stream audio, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() => Disposed = true;
    }
}
