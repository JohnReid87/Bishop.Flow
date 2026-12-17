namespace Wafl.Tests.Words;

public class WordsEnvelopeTests
{
    private static readonly string Salt = Convert.ToBase64String(new byte[WordsEnvelope.SaltBytes]);
    private static readonly string Nonce = Convert.ToBase64String(new byte[WordsEnvelope.NonceBytes]);
    private static readonly string Ciphertext = Convert.ToBase64String(new byte[40]);

    [Fact]
    public void Write_ThenRead_RoundTrips_WithTheWireNames()
    {
        var envelope = new WordsEnvelope(1, "argon2id", 131072, 3, 1, Salt, Nonce, Ciphertext);

        string json = envelope.Write();

        json.Should().Contain("\"v\":1").And.Contain("\"memoryKiB\":131072").And.Contain("\"ciphertext\":");
        WordsEnvelope.Read(json).Should().Be(envelope);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"glossary\": [\"Roslyn\"]}")]
    public void Read_NotAnEnvelope_IsNull(string json) => WordsEnvelope.Read(json).Should().BeNull();

    [Theory]
    [InlineData("version")]
    [InlineData("kdf")]
    [InlineData("memory")]
    [InlineData("iterations")]
    [InlineData("parallelism")]
    [InlineData("salt")]
    [InlineData("nonce")]
    [InlineData("short ciphertext")]
    [InlineData("long ciphertext")]
    [InlineData("not base64")]
    public void Read_OutsideTheShape_IsNull(string wrong)
    {
        var good = new WordsEnvelope(1, "argon2id", 131072, 3, 1, Salt, Nonce, Ciphertext);
        WordsEnvelope bad = wrong switch
        {
            "version" => good with { V = 2 },
            "kdf" => good with { Kdf = "pbkdf2" },
            "memory" => good with { MemoryKiB = KdfSettings.MaxMemoryKiB + 1 },
            "iterations" => good with { Iterations = 0 },
            "parallelism" => good with { Parallelism = KdfSettings.MaxParallelism + 1 },
            "salt" => good with { Salt = Convert.ToBase64String(new byte[8]) },
            "nonce" => good with { Nonce = Convert.ToBase64String(new byte[16]) },
            "short ciphertext" => good with { Ciphertext = Convert.ToBase64String(new byte[WordsEnvelope.TagBytes - 1]) },
            "long ciphertext" => good with { Ciphertext = Convert.ToBase64String(new byte[WordsDocument.MaxBytes + WordsEnvelope.TagBytes + 1]) },
            _ => good with { Ciphertext = "%%%" },
        };

        WordsEnvelope.Read(bad.Write()).Should().BeNull();
    }

    [Fact]
    public void TheLargestDocument_FitsTheEnvelopeLimit()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", new KdfSettings(KdfSettings.MinMemoryKiB, 1, 1));

        string json = WordsCipher.Encrypt(new string('x', WordsDocument.MaxBytes), key).Write();

        json.Length.Should().BeLessThan(WordsEnvelope.MaxBytes);
        WordsEnvelope.Read(json).Should().NotBeNull();
    }
}
