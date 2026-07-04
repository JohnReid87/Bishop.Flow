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
    [InlineData("large-v3-turbo", GgmlType.LargeV3Turbo)]
    public void FromId_KnownId_MapsToMatchingGgmlType(string id, GgmlType expected)
    {
        WhisperModel.FromId(id).GgmlType.Should().Be(expected);
    }

    [Theory]
    [InlineData("tiny.en", "Tiny — fastest", "ggml-tiny.en.bin")]
    [InlineData("base.en", "Base — balanced", "ggml-base.en.bin")]
    [InlineData("small.en", "Small — accurate", "ggml-small.en.bin")]
    [InlineData("medium.en", "Medium — high accuracy (GPU)", "ggml-medium.en.bin")]
    [InlineData("large-v3-turbo", "Large v3 Turbo — recommended (GPU)", "ggml-large-v3-turbo.bin")]
    public void FromId_KnownId_ExposesTheModelMetadata(string id, string displayName, string fileName)
    {
        var model = WhisperModel.FromId(id);

        model.Id.Should().Be(id);
        model.DisplayName.Should().Be(displayName);
        model.FileName.Should().Be(fileName);
    }

    [Fact]
    public void SmallEn_ResolvesByItsOwnId_NotTheDefaultFallback()
    {
        // FromId falls back to Default (== SmallEn), so a blanked SmallEn.Id would still resolve
        // to the right record. Pin the literal id directly to observe that lookup key.
        WhisperModel.SmallEn.Id.Should().Be("small.en");
    }

    [Fact]
    public void FromId_IsCaseInsensitive()
    {
        WhisperModel.FromId("Small.EN").Should().Be(WhisperModel.SmallEn);
    }

    [Theory]
    [InlineData("large.en")]
    [InlineData("")]
    [InlineData(null)]
    public void FromId_UnknownOrMissing_FallsBackToDefault(string? id)
    {
        WhisperModel.FromId(id).Should().Be(WhisperModel.Default);
    }

    [Fact]
    public void Default_IsSmallEn()
    {
        WhisperModel.Default.Should().Be(WhisperModel.SmallEn);
    }

    [Fact]
    public void All_ListsTheOfferedModelsInAccuracyOrder()
    {
        WhisperModel.All.Should().Equal(
            [WhisperModel.TinyEn, WhisperModel.BaseEn, WhisperModel.SmallEn, WhisperModel.MediumEn, WhisperModel.LargeV3Turbo]);
    }

    [Fact]
    public void SmallEn_SizeReadsAsTheAdvertised466Mb()
    {
        // The download tooltip/balloon divides by 1,000,000, so the constant must round to "466 MB".
        (WhisperModel.SmallEn.SizeBytes / 1_000_000).Should().Be(466);
    }

    [Fact]
    public void EveryModel_HasAPositiveApproximateSize()
    {
        // A zero/negative size would divide-by-zero the percentage and break the progress tooltip.
        WhisperModel.All.Should().OnlyContain(model => model.SizeBytes > 0);
    }
}
