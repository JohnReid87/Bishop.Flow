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

    /// <summary>Can't be said for sure (a mumble, a made-up word), so left out of every score.</summary>
    Unclear,
}

/// <summary>One clip in the review window's list. Raises <see cref="PropertyChanged"/> when its review
/// changes, so the list's status mark follows.</summary>
internal sealed class ReviewItem(string id, SavedClip clip) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; } = id;

    public SavedClip Clip { get; private set; } = clip;

    public ReviewStatus Status => ReviewSession.StatusOf(Clip);

    /// <summary>Still to do in this session: unreviewed, or in a second pass, not yet checked.</summary>
    public bool Pending { get; private set; }

    /// <summary>"14 Dec 21:38 · 3.2 s", for the list.</summary>
    public string Label => $"{Clip.RecordedAt.ToLocalTime():d MMM HH:mm} · {Clip.AudioSeconds:F1} s";

    /// <summary>The text as it stands (the correction once reviewed), for the list.</summary>
    public string Preview => ReviewSession.StartingText(Clip) is { Length: > 0 } text ? text : "(nothing heard)";

    internal void Update(SavedClip clip, bool pending)
    {
        Clip = clip;
        Pending = pending;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <summary>
/// The review window's state over a <see cref="ClipLibrary"/>: every clip, oldest first, with its review
/// status, and saving or deleting one. Kept apart from the window so it can be tested.
/// </summary>
/// <remarks>
/// With <see cref="SecondOpinions"/> from <c>bench.ps1 compare</c>, the other engines' versions of each
/// clip are offered beside it. A second pass (<see cref="DisagreementsOnly"/>) lists only the clips an
/// engine disagrees on, and works through the ones not yet checked, since the first pass's references
/// were made by proof-reading the app's own plausible text.
/// </remarks>
internal sealed class ReviewSession
{
    private readonly ClipLibrary _library;

    public ReviewSession(ClipLibrary library, SecondOpinions? opinions = null, bool disagreementsOnly = false)
    {
        _library = library;
        Opinions = opinions;
        DisagreementsOnly = disagreementsOnly && opinions is not null;
        IEnumerable<(string Id, SavedClip Clip)> clips = library.List();
        if (DisagreementsOnly)
        {
            // Checked clips stay listed even once they agree, so the pass's progress holds. Most disputed
            // first: where every other engine disagrees, the saved text is likeliest to be wrong.
            clips = clips
                .Select(c => (Clip: c, Disputes: opinions!.For(c.Id, StartingText(c.Clip)).Count(o => o.Differs)))
                .Where(x => opinions!.IsChecked(x.Clip.Id) || (!x.Clip.Clip.Unclear && x.Disputes > 0))
                .OrderByDescending(x => x.Disputes)
                .Select(x => x.Clip)
                .ToList();
        }

        Items = [.. clips.Select(c => new ReviewItem(c.Id, c.Clip))];
        foreach (ReviewItem item in Items)
        {
            item.Update(item.Clip, IsPending(item.Id, item.Clip));
        }
    }

    public ObservableCollection<ReviewItem> Items { get; }

    /// <summary>The other engines' versions of the clips, if <c>bench.ps1 compare</c> has run.</summary>
    public SecondOpinions? Opinions { get; }

    /// <summary>A second pass: only the clips another engine disagrees on.</summary>
    public bool DisagreementsOnly { get; }

    /// <summary>"42 of 161 reviewed (5 corrected, 2 unclear)", or for a second pass, "12 of 30 disagreements checked (…)".</summary>
    public string Progress
    {
        get
        {
            int done = Items.Count(item => !item.Pending);
            string detail =
                $"{Items.Count(item => item.Status == ReviewStatus.Corrected)} corrected, " +
                $"{Items.Count(item => item.Status == ReviewStatus.Unclear)} unclear";
            return DisagreementsOnly
                ? $"{done} of {Items.Count} disagreements checked ({detail})"
                : $"{done} of {Items.Count} reviewed ({detail})";
        }
    }

    /// <summary>The model's text was right if, normalised as accuracy is scored, it matches.</summary>
    public static ReviewStatus StatusOf(SavedClip clip) =>
        clip.Unclear ? ReviewStatus.Unclear
        : clip.Reference is null ? ReviewStatus.Unreviewed
        : WordErrors.Count(clip.Reference, clip.Transcript ?? "").Errors == 0 ? ReviewStatus.Confirmed
        : ReviewStatus.Corrected;

    /// <summary>What the edit box starts with: the correction if there is one, else the model's text.</summary>
    public static string StartingText(SavedClip clip) => clip.Reference ?? clip.Transcript ?? "";

    /// <summary>The other engines' versions of <paramref name="item"/>, against its current text.</summary>
    public IReadOnlyList<SecondOpinion> OpinionsOf(ReviewItem item) =>
        Opinions?.For(item.Id, StartingText(item.Clip)) ?? [];

    /// <summary>The first pending clip after <paramref name="after"/> (from the start when null),
    /// wrapping round; null when none is left.</summary>
    public ReviewItem? NextUnreviewed(ReviewItem? after = null)
    {
        int start = after is null ? 0 : Items.IndexOf(after) + 1;
        return Items.Skip(start).Concat(Items.Take(start)).FirstOrDefault(item => item.Pending);
    }

    /// <summary>Saves <paramref name="text"/> (trimmed) as the clip's reference, checked against the
    /// other versions if there are any.</summary>
    public void Save(ReviewItem item, string text)
    {
        string reference = text.Trim();
        _library.SetReference(item.Id, reference);
        Finish(item, item.Clip with { Reference = reference, Unclear = false });
    }

    /// <summary>Marks the clip unclear: it can't be said for sure, so it's left out of every score.</summary>
    public void MarkUnclear(ReviewItem item)
    {
        _library.MarkUnclear(item.Id);
        Finish(item, item.Clip with { Unclear = true });
    }

    /// <summary>Deletes the clip's files and removes it from the list.</summary>
    public void Delete(ReviewItem item)
    {
        _library.Delete(item.Id);
        Items.Remove(item);
    }

    private void Finish(ReviewItem item, SavedClip clip)
    {
        if (Opinions is not null && OpinionsOf(item).Count > 0)
        {
            Opinions.MarkChecked(item.Id);
        }

        item.Update(clip, IsPending(item.Id, clip));
    }

    private bool IsPending(string id, SavedClip clip) =>
        DisagreementsOnly
            ? !Opinions!.IsChecked(id)
            : clip.Reference is null && !clip.Unclear;
}
