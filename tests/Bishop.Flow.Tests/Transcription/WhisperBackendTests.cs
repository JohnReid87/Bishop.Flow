using Bishop.Flow.Transcription;
using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Tests.Transcription;

public class WhisperBackendTests
{
    [Theory]
    [InlineData("auto")]
    [InlineData("cuda")]
    [InlineData("vulkan")]
    [InlineData("cpu")]
    public void FromId_KnownId_ResolvesToThatBackend(string id)
    {
        WhisperBackend.FromId(id).Id.Should().Be(id);
    }

    [Fact]
    public void FromId_IsCaseInsensitive()
    {
        WhisperBackend.FromId("Vulkan").Should().Be(WhisperBackend.Vulkan);
    }

    [Theory]
    [InlineData("metal")]
    [InlineData("")]
    [InlineData(null)]
    public void FromId_UnknownOrMissing_FallsBackToDefault(string? id)
    {
        WhisperBackend.FromId(id).Should().Be(WhisperBackend.Default);
    }

    [Fact]
    public void Default_IsAuto()
    {
        WhisperBackend.Default.Should().Be(WhisperBackend.Auto);
    }

    [Fact]
    public void All_ListsAutoThenTheForcedBackends()
    {
        WhisperBackend.All.Should().Equal(
            [WhisperBackend.Auto, WhisperBackend.Cuda, WhisperBackend.Vulkan, WhisperBackend.Cpu]);
    }

    [Fact]
    public void Auto_HasNoForcedLibrary_AndKeepsTheFullProbeOrder()
    {
        WhisperBackend.Auto.ForcedLibrary.Should().BeNull();
        WhisperBackend.Auto.ResolveLibraryOrder().Should().Equal(
            [RuntimeLibrary.Cuda, RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu]);
    }

    [Fact]
    public void Cuda_ProbesCudaThenCpu()
    {
        WhisperBackend.Cuda.ResolveLibraryOrder().Should().Equal(
            [RuntimeLibrary.Cuda, RuntimeLibrary.Cpu]);
    }

    [Fact]
    public void Vulkan_ProbesVulkanThenCpu()
    {
        WhisperBackend.Vulkan.ResolveLibraryOrder().Should().Equal(
            [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu]);
    }

    [Fact]
    public void Cpu_ProbesCpuAlone()
    {
        WhisperBackend.Cpu.ResolveLibraryOrder().Should().Equal([RuntimeLibrary.Cpu]);
    }

    [Fact]
    public void EveryForcedOrder_EndsInCpuSoAFailedLoadStillTranscribes()
    {
        WhisperBackend.All.Should().OnlyContain(backend => backend.ResolveLibraryOrder().Last() == RuntimeLibrary.Cpu);
    }
}
