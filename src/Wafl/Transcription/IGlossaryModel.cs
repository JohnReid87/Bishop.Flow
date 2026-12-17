namespace Wafl.Transcription;

/// <summary>
/// The one thing the words need from the speech model: swapping its glossary while it runs. Split out
/// of <see cref="ILocalTranscriptionService"/> so <see cref="Words.WordsService"/> depends on no more
/// than it uses.
/// </summary>
internal interface IGlossaryModel
{
    /// <summary>
    /// Replaces the glossary the engine biases toward — an empty list turns biasing off — without
    /// restarting the app. Before warm-up completes it only records the terms for warm-up to use.
    /// Dictation keeps working throughout; a press during the swap waits for it. Returns <c>false</c>
    /// (having logged why) if the swap failed and the previous glossary is still in use.
    /// </summary>
    Task<bool> SetGlossaryAsync(IReadOnlyList<string> terms);
}
