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
    [InlineData("parakeet-v2", typeof(ParakeetModel))]
    [InlineData("PARAKEET-V2", typeof(ParakeetModel))]
    [InlineData("small.en", typeof(WhisperModel))]
    [InlineData("large-v3-turbo", typeof(WhisperModel))]
    public void FromId_ResolvesEitherEngine(string id, Type engineModel)
    {
        SpeechModels.FromId(id).Should().BeOfType(engineModel);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no-such-model")]
    public void FromId_UnknownId_FallsBackToTheDefault(string? id)
    {
        SpeechModels.FromId(id).Should().BeSameAs(SpeechModels.Default);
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
    [Theory]
    [InlineData("parakeet-unified")]
    [InlineData("parakeet-v2")]
    public void EveryModel_HasTheFourTransducerFiles_WithHashesOnTheOnnxWeights(string id)
    {
        var model = (ParakeetModel)SpeechModels.FromId(id);
        model.Files.Select(f => f.Name).Should().BeEquivalentTo(
            ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"]);
        model.Files.Where(f => f.Name.EndsWith(".onnx", StringComparison.Ordinal))
            .Should().OnlyContain(f => f.Sha256 != null && f.Sha256.Length == 64);
        model.SizeBytes.Should().Be(model.Files.Sum(f => f.SizeBytes));
    }

    [Theory]
    [InlineData("parakeet-unified")]
    [InlineData("parakeet-v2")]
    public void UrlFor_PinsTheExactRevision(string id)
    {
        var model = (ParakeetModel)SpeechModels.FromId(id);
        Uri url = model.UrlFor(model.Files[0]);

        url.ToString().Should().Be(
            $"https://huggingface.co/{model.Repository}/resolve/{model.Revision}/encoder.int8.onnx");
        model.Revision.Should().MatchRegex("^[0-9a-f]{40}$"); // a commit hash, never a moving branch name
    }
}
