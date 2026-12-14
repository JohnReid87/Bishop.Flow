using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class SpeechModelsTests
{
    [Fact]
    public void Default_IsParakeetUnified_AndMatchesTheSettingsDefault()
    {
        SpeechModels.Default.Should().BeSameAs(ParakeetModel.Unified);
        SpeechModels.Default.Id.Should().Be(AppSettings.DefaultModel);
    }

    [Theory]
    [InlineData("parakeet-unified", typeof(ParakeetModel))]
    [InlineData("PARAKEET-UNIFIED", typeof(ParakeetModel))]
    [InlineData("large-v3-turbo", typeof(WhisperModel))]
    public void FromId_ResolvesEitherEngine(string id, Type engineModel)
    {
        SpeechModels.FromId(id).Should().BeOfType(engineModel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-such-model")]
    [InlineData("small.en")]    // dropped Whisper models
    [InlineData("tiny.en")]
    [InlineData("parakeet-v2")] // dropped Parakeet model
    public void FromId_UnknownOrDroppedId_FallsBackToTheDefault(string? id)
    {
        SpeechModels.Find(id).Should().BeNull();
        SpeechModels.FromId(id).Should().BeSameAs(SpeechModels.Default);
    }

    [Fact]
    public void All_OffersParakeetUnifiedThenWhisperTurbo()
    {
        SpeechModels.All.Should().Equal(ParakeetModel.Unified, WhisperModel.LargeV3Turbo);
    }

    [Fact]
    public void All_ListsParakeetFirstThenWhisper_WithUniqueIds()
    {
        SpeechModels.All[0].Should().BeSameAs(ParakeetModel.Unified);
        SpeechModels.All.Should().HaveCount(ParakeetModel.All.Count + WhisperModel.All.Count);
        SpeechModels.All.Select(m => m.Id).Should().OnlyHaveUniqueItems();
    }
}

public class ParakeetModelTests
{
    [Fact]
    public void Unified_HasTheFourTransducerFiles_WithHashesOnTheOnnxWeights()
    {
        ParakeetModel model = ParakeetModel.Unified;
        model.Files.Select(f => f.Name).Should().BeEquivalentTo(
            ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"]);
        model.Files.Where(f => f.Name.EndsWith(".onnx", StringComparison.Ordinal))
            .Should().OnlyContain(f => f.Sha256 != null && f.Sha256.Length == 64);
        model.SizeBytes.Should().Be(model.Files.Sum(f => f.SizeBytes));
    }

    [Fact]
    public void UrlFor_PinsTheExactRevision()
    {
        ParakeetModel model = ParakeetModel.Unified;
        Uri url = model.UrlFor(model.Files[0]);

        url.ToString().Should().Be(
            $"https://huggingface.co/{model.Repository}/resolve/{model.Revision}/encoder.int8.onnx");
        model.Revision.Should().MatchRegex("^[0-9a-f]{40}$"); // a commit hash, never a moving branch name
    }
}
