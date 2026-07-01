using Bishop.Flow.Transcription;
using Whisper.net.Ggml;

namespace Bishop.Flow.Tests.Transcription;

public class WhisperModelTests
{
    [Theory]
    [InlineData("tiny.en", GgmlType.TinyEn)]
    [InlineData("base.en", GgmlType.BaseEn)]
    [InlineData("small.en", GgmlType.SmallEn)]
    [InlineData("medium.en", GgmlType.MediumEn)]
    public void FromId_KnownId_MapsToMatchingGgmlType(string id, GgmlType expected)
    {
        Assert.Equal(expected, WhisperModel.FromId(id).GgmlType);
    }

    [Fact]
    public void FromId_IsCaseInsensitive()
    {
        Assert.Equal(WhisperModel.SmallEn, WhisperModel.FromId("Small.EN"));
    }

    [Theory]
    [InlineData("large.en")]
    [InlineData("")]
    [InlineData(null)]
    public void FromId_UnknownOrMissing_FallsBackToDefault(string? id)
    {
        Assert.Equal(WhisperModel.Default, WhisperModel.FromId(id));
    }

    [Fact]
    public void Default_IsSmallEn()
    {
        Assert.Equal(WhisperModel.SmallEn, WhisperModel.Default);
    }

    [Fact]
    public void All_ListsTheOfferedModelsInAccuracyOrder()
    {
        Assert.Equal(
            [WhisperModel.TinyEn, WhisperModel.BaseEn, WhisperModel.SmallEn, WhisperModel.MediumEn],
            WhisperModel.All);
    }

    [Fact]
    public void SmallEn_SizeReadsAsTheAdvertised466Mb()
    {
        // The download tooltip/balloon divides by 1,000,000, so the constant must round to "466 MB".
        Assert.Equal(466, WhisperModel.SmallEn.SizeBytes / 1_000_000);
    }

    [Fact]
    public void EveryModel_HasAPositiveApproximateSize()
    {
        // A zero/negative size would divide-by-zero the percentage and break the progress tooltip.
        Assert.All(WhisperModel.All, model => Assert.True(model.SizeBytes > 0));
    }
}
