using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class ModelDownloadProgressEventArgsTests
{
    [Fact]
    public void Constructor_ExposesModelIdBytesReceivedAndTotalBytes()
    {
        var args = new ModelDownloadProgressEventArgs("small.en", bytesReceived: 1_024, totalBytes: 466_000_000);

        args.ModelId.Should().Be("small.en");
        args.BytesReceived.Should().Be(1_024);
        args.TotalBytes.Should().Be(466_000_000);
    }
}
