namespace Wafl.Tests.Words;

public class WordsCipherTests
{
    private static readonly KdfSettings Cheap = new(KdfSettings.MinMemoryKiB, 1, 1);
    private const string Document = """{"Glossary":["Roslyn"],"Replacements":[]}""";

    [Fact]
    public void Encrypt_ThenDecrypt_RoundTrips_WithNothingReadableInTheEnvelope()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", Cheap);

        string json = WordsCipher.Encrypt(Document, key).Write();

        json.Should().NotContain("Roslyn");
        WordsCipher.Decrypt(WordsEnvelope.Read(json)!, key).Should().Be(Document);
    }

    [Fact]
    public void Encrypt_UsesANewNonceEachTime()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", Cheap);

        WordsCipher.Encrypt(Document, key).Nonce.Should().NotBe(WordsCipher.Encrypt(Document, key).Nonce);
    }

    [Fact]
    public void Unlock_TheRightPassphrase_GivesTheKey_AndTrimsIt()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", Cheap);
        WordsEnvelope envelope = WordsCipher.Encrypt(Document, key);

        WordsCipher.Unlock("  correct horse battery ", envelope).Should().Be(key);
    }

    [Fact]
    public void Unlock_TheWrongPassphrase_IsNull()
    {
        WordsEnvelope envelope = WordsCipher.Encrypt(Document, WordsCipher.NewKey("correct horse battery", Cheap));

        WordsCipher.Unlock("Correct horse battery", envelope).Should().BeNull();
    }

    [Fact]
    public void Decrypt_UnderAnotherSalt_IsNull()
    {
        WordsEnvelope envelope = WordsCipher.Encrypt(Document, WordsCipher.NewKey("correct horse battery", Cheap));

        WordsCipher.Decrypt(envelope, WordsCipher.NewKey("correct horse battery", Cheap)).Should().BeNull();
    }

    [Fact]
    public void Decrypt_AlteredCiphertext_IsNull()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", Cheap);
        WordsEnvelope envelope = WordsCipher.Encrypt(Document, key);
        byte[] sealedBytes = Convert.FromBase64String(envelope.Ciphertext);
        sealedBytes[0] ^= 1;

        WordsCipher.Decrypt(envelope with { Ciphertext = Convert.ToBase64String(sealedBytes) }, key).Should().BeNull();
    }

    [Fact]
    public void Decrypt_WithTheSettingsChanged_IsNull_SinceTheyreBoundToTheCiphertext()
    {
        WordsKey key = WordsCipher.NewKey("correct horse battery", Cheap);
        WordsEnvelope envelope = WordsCipher.Encrypt(Document, key) with { Iterations = 2 };

        WordsCipher.Decrypt(envelope, key with { Settings = envelope.Settings }).Should().BeNull();
    }

    [Fact]
    public void DeriveKey_IsTheSameForTheSamePassphraseSaltAndSettings()
    {
        byte[] salt = new byte[WordsEnvelope.SaltBytes];

        WordsCipher.DeriveKey("correct horse battery", salt, Cheap)
            .Should().Be(WordsCipher.DeriveKey("correct horse battery", salt, Cheap));
    }

    [Fact]
    public void DeriveKey_OutOfBounds_Throws()
    {
        Action act = () => WordsCipher.DeriveKey("correct horse battery", new byte[16], new KdfSettings(1024, 1, 1));

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Prepare_NormalisesTheUnicodeForm() =>
        WordsCipher.Prepare("cafe\u0301 au lait").Should().Be(WordsCipher.Prepare("caf\u00e9 au lait"));

    [Fact]
    public void DefaultSettings_AreWithinBounds() => KdfSettings.Default.InBounds.Should().BeTrue();
}
