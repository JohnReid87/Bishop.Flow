using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class ModelDownloadProgressEventArgsTests
{
    [Fact]
    public void Constructor_ExposesModelIdBytesReceivedAndTotalBytes()
    {
        var args = new ModelDownloadProgressEventArgs("small.en", bytesReceived: 1_024, totalBytes: 466_000_000);

        Assert.Equal("small.en", args.ModelId);
        Assert.Equal(1_024, args.BytesReceived);
        Assert.Equal(466_000_000, args.TotalBytes);
    }
}
