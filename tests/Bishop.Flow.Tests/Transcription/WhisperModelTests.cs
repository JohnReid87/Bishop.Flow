using Bishop.Flow.Transcription;
using Whisper.net.Ggml;

namespace Bishop.Flow.Tests.Transcription;

public class WhisperModelTests
{
    [Fact]
    public void All_OffersOnlyLargeV3Turbo()
    {
        WhisperModel.All.Should().Equal([WhisperModel.LargeV3Turbo]);
    }

    [Fact]
    public void LargeV3Turbo_DownloadsTheFullPrecisionTurboWeights()
    {
        WhisperModel model = WhisperModel.LargeV3Turbo;

        model.Id.Should().Be("large-v3-turbo");
        model.GgmlType.Should().Be(GgmlType.LargeV3Turbo);
        model.Quantization.Should().Be(QuantizationType.NoQuantization);
        model.FileName.Should().Be("ggml-large-v3-turbo.bin");
        (model.SizeBytes / 1_000_000).Should().Be(1_624);
    }
}
