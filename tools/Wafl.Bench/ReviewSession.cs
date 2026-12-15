using System.Collections.ObjectModel;
using System.ComponentModel;
using Wafl.Clips;

namespace Wafl.Bench;

/// <summary>Where a clip is in review.</summary>
internal enum ReviewStatus
{
    /// <summary>No reference text yet.</summary>
    Unreviewed,

    /// <summary>Reviewed, and the model's text was right (case, punctuation and fillers aside).</summary>
    Confirmed,

    /// <summary>Reviewed, with a correction.</summary>
    Corrected,
}

/// <summary>One clip in the review window's list. Raises <see cref="PropertyChanged"/> when its review
/// changes, so the list's status mark follows.</summary>
internal sealed class ReviewItem(string id, SavedClip clip) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; } = id;

    public SavedClip Clip { get; private set; } = clip;

    public ReviewStatus Status => ReviewSession.StatusOf(Clip);

    /// <summary>"14 Dec 21:38 · 3.2 s", for the list.</summary>
    public string Label => $"{Clip.RecordedAt.ToLocalTime():d MMM HH:mm} · {Clip.AudioSeconds:F1} s";

    /// <summary>The text as it stands (the correction once reviewed), for the list.</summary>
    public string Preview => ReviewSession.StartingText(Clip) is { Length: > 0 } text ? text : "(nothing heard)";

    internal void Update(SavedClip clip)
    {
        Clip = clip;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <summary>
/// The review window's state over a <see cref="ClipLibrary"/>: every clip, oldest first, with its review
/// status, and saving or deleting one. Kept apart from the window so it can be tested.
/// </summary>
internal sealed class ReviewSession
{
    private readonly ClipLibrary _library;

    public ReviewSession(ClipLibrary library)
    {
        _library = library;
        Items = [.. library.List().Select(c => new ReviewItem(c.Id, c.Clip))];
    }

    public ObservableCollection<ReviewItem> Items { get; }

    public int ReviewedCount => Items.Count(item => item.Status != ReviewStatus.Unreviewed);

    /// <summary>"42 of 161 reviewed (5 corrected)".</summary>
    public string Progress =>
        $"{ReviewedCount} of {Items.Count} reviewed ({Items.Count(item => item.Status == ReviewStatus.Corrected)} corrected)";

    /// <summary>The model's text was right if, normalised as accuracy is scored, it matches.</summary>
    public static ReviewStatus StatusOf(SavedClip clip) =>
        clip.Reference is null ? ReviewStatus.Unreviewed
        : WordErrors.Count(clip.Reference, clip.Transcript ?? "").Errors == 0 ? ReviewStatus.Confirmed
        : ReviewStatus.Corrected;

    /// <summary>What the edit box starts with: the correction if there is one, else the model's text.</summary>
    public static string StartingText(SavedClip clip) => clip.Reference ?? clip.Transcript ?? "";

    /// <summary>The first unreviewed clip after <paramref name="after"/> (from the start when null),
    /// wrapping round; null when every clip is reviewed.</summary>
    public ReviewItem? NextUnreviewed(ReviewItem? after = null)
    {
        int start = after is null ? 0 : Items.IndexOf(after) + 1;
        return Items.Skip(start).Concat(Items.Take(start)).FirstOrDefault(item => item.Status == ReviewStatus.Unreviewed);
    }

    /// <summary>Saves <paramref name="text"/> (trimmed) as the clip's reference.</summary>
    public void Save(ReviewItem item, string text)
    {
        string reference = text.Trim();
        _library.SetReference(item.Id, reference);
        item.Update(item.Clip with { Reference = reference });
    }

    /// <summary>Deletes the clip's files and removes it from the list.</summary>
    public void Delete(ReviewItem item)
    {
        _library.Delete(item.Id);
        Items.Remove(item);
    }
}
