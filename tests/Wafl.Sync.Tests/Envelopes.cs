using Wafl.Words;

namespace Wafl.Sync.Tests;

/// <summary>Encrypted words documents to upload, as the app makes them, under one cheap test key.</summary>
internal static class Envelopes
{
    private static readonly WordsKey Key =
        WordsCipher.DeriveKey("correct horse battery", new byte[WordsEnvelope.SaltBytes], new KdfSettings(KdfSettings.MinMemoryKiB, 1, 1));

    /// <summary>An envelope holding a glossary of <paramref name="glossary"/>.</summary>
    public static string Of(params string[] glossary) => WordsCipher.Encrypt(WordsDocument.Write(glossary, []), Key).Write();
}
