using System.IO;
using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public class SpeechModelsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultFor_IsTheGpuModelOnlyWhenTheGpuRuntimeIsInstalled(bool gpuInstalled)
    {
        SpeechModels.DefaultFor(gpuInstalled).Should().BeSameAs(gpuInstalled ? ParakeetModel.Gpu : ParakeetModel.Cpu);
    }

    [Fact]
    public void For_OffersTheGpuModelFirst_OnlyWhenTheGpuRuntimeIsInstalled()
    {
        SpeechModels.For(gpuInstalled: false).Should().Equal(ParakeetModel.Cpu);
        SpeechModels.For(gpuInstalled: true).Should().Equal(ParakeetModel.Gpu, ParakeetModel.Cpu);
    }

    [Theory]
    [InlineData("parakeet-unified", false, "parakeet-unified")]
    [InlineData("PARAKEET-UNIFIED", true, "parakeet-unified")]
    [InlineData("parakeet-unified-gpu", true, "parakeet-unified-gpu")]
    [InlineData("parakeet-unified-gpu", false, "parakeet-unified")] // no GPU runtime: the CPU model
    public void FromId_ResolvesOfferedModels(string id, bool gpuInstalled, string expected)
    {
        SpeechModels.FromId(id, gpuInstalled).Id.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]                // the settings default: unset
    [InlineData("no-such-model")]
    [InlineData("large-v3-turbo")]  // dropped Whisper models
    [InlineData("small.en")]
    [InlineData("parakeet-v2")]     // dropped Parakeet model
    public void FromId_UnsetUnknownOrDroppedId_FallsBackToTheMachineDefault(string? id)
    {
        foreach (bool gpuInstalled in new[] { false, true })
        {
            SpeechModels.Find(id, gpuInstalled).Should().BeNull();
            SpeechModels.FromId(id, gpuInstalled).Should().BeSameAs(SpeechModels.DefaultFor(gpuInstalled));
        }
    }

    [Fact]
    public void TheSettingsDefault_IsUnset_SoTheMachineDecides()
    {
        AppSettings.DefaultModel.Should().BeEmpty();
    }
}

public class ParakeetModelTests
{
    [Fact]
    public void Cpu_IsTheInt8Export_WithHashesOnTheOnnxWeights()
    {
        ParakeetModel model = ParakeetModel.Cpu;
        model.UsesGpu.Should().BeFalse();
        model.Files.Select(f => f.Name).Should().BeEquivalentTo(
            ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"]);
        new[] { model.Encoder, model.Decoder, model.Joiner }.Should().BeSubsetOf(model.Files.Select(f => f.Name));
        model.Files.Where(f => f.Name.EndsWith(".onnx", StringComparison.Ordinal))
            .Should().OnlyContain(f => f.Sha256 != null && f.Sha256.Length == 64);
        model.SizeBytes.Should().Be(model.Files.Sum(f => f.SizeBytes));
    }

    [Fact]
    public void Gpu_IsTheFullPrecisionExport_WithItsExternalEncoderWeights()
    {
        ParakeetModel model = ParakeetModel.Gpu;
        model.UsesGpu.Should().BeTrue();
        model.Files.Select(f => f.Name).Should().BeEquivalentTo(
            ["encoder.onnx", "encoder.weights", "decoder.onnx", "joiner.onnx", "tokens.txt"]);
        new[] { model.Encoder, model.Decoder, model.Joiner }.Should().BeSubsetOf(model.Files.Select(f => f.Name));
        model.Files.Where(f => f.Name != ParakeetModel.Tokens)
            .Should().OnlyContain(f => f.Sha256 != null && f.Sha256.Length == 64);
    }

    [Fact]
    public void TheModels_HaveDistinctIdsAndDirectories()
    {
        ParakeetModel.Cpu.Id.Should().NotBe(ParakeetModel.Gpu.Id);
        ParakeetModel.Cpu.DirectoryName.Should().NotBe(ParakeetModel.Gpu.DirectoryName);
    }

    [Fact]
    public void UrlFor_PinsTheExactRevision()
    {
        foreach (ParakeetModel model in new[] { ParakeetModel.Cpu, ParakeetModel.Gpu })
        {
            Uri url = model.UrlFor(model.Files[0]);

            url.ToString().Should().Be(
                $"https://huggingface.co/{model.Repository}/resolve/{model.Revision}/{model.Files[0].Name}");
            model.Revision.Should().MatchRegex("^[0-9a-f]{40}$"); // a commit hash, never a moving branch name
        }
    }
}

public sealed class GpuRuntimeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("bishop-flow-gpu-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void IsInstalledIn_EveryRequiredFilePresent_IsTrue()
    {
        foreach (string file in GpuRuntime.RequiredFiles)
        {
            File.WriteAllText(Path.Combine(_dir, file), "");
        }

        GpuRuntime.IsInstalledIn(_dir).Should().BeTrue();
    }

    [Fact]
    public void IsInstalledIn_AnyRequiredFileMissing_IsFalse()
    {
        foreach (string missing in GpuRuntime.RequiredFiles)
        {
            foreach (string file in GpuRuntime.RequiredFiles)
            {
                string path = Path.Combine(_dir, file);
                if (file == missing)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllText(path, "");
                }
            }

            GpuRuntime.IsInstalledIn(_dir).Should().BeFalse(missing);
        }
    }
}
