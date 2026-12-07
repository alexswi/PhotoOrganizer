using PhotoOrganizer.Core.Grouping;

namespace PhotoOrganizer.Core.Review;

/// <summary>
/// Everything the review screen shows that is not pixels: the Session's Photos in capture order, its Sequences,
/// the current Photo and the direction of travel. No screen code: every key of the review is one call here,
/// and the screen redraws on <see cref="Changed"/>.
/// </summary>
/// <remarks>
/// Not thread-safe: the screen calls it from its own thread only.
/// Calls that change nothing (a step past either end of the Session) do not raise <see cref="Changed"/>.
/// </remarks>
public sealed class ReviewState
{
    readonly int[] sequenceOf;   // Sequence index of each Photo

    /// <param name="session">The Session under review.</param>
    /// <param name="photos">Its Photos, in any order; they are put in capture order here.</param>
    /// <param name="start">Position of the Photo to open on; brought inside the Session if outside.</param>
    public ReviewState(SessionSummary session, IEnumerable<ReviewPhoto> photos, int start = 0)
    {
        Session = session;
        // Ties in capture time are broken by Photo id, so the order is the same every time the Session is opened.
        Photos = photos.OrderBy(p => p.CaptureTime).ThenBy(p => p.Id).ToList();
        if (Photos.Count == 0) throw new ArgumentException("A Session under review has at least one Photo.", nameof(photos));
        Sequences = Grouping.Sequences.Split(Photos, p => p.CaptureTime, p => p.Camera);
        sequenceOf = new int[Photos.Count];
        for (int s = 0; s < Sequences.Count; s++)
            for (int i = Sequences[s].Start; i < Sequences[s].End; i++) sequenceOf[i] = s;
        Current = Math.Clamp(start, 0, Photos.Count - 1);
    }

    public SessionSummary Session { get; }

    /// <summary>The Session's Photos in capture order. Positions in this list are what <see cref="Current"/> and <see cref="Sequence"/> refer to.</summary>
    public IReadOnlyList<ReviewPhoto> Photos { get; }

    public IReadOnlyList<Sequence> Sequences { get; }

    /// <summary>Position of the current Photo in <see cref="Photos"/>.</summary>
    public int Current { get; private set; }

    /// <summary>+1 after a step forward, −1 after a step back. Images are loaded ahead in this direction.</summary>
    public int Direction { get; private set; } = +1;

    public ReviewPhoto CurrentPhoto => Photos[Current];

    public int CurrentSequenceIndex => sequenceOf[Current];

    public Sequence CurrentSequence => Sequences[CurrentSequenceIndex];

    /// <summary>1 for the first Photo of its Sequence, as in "Photo 4 of 8".</summary>
    public int PositionInSequence => Current - CurrentSequence.Start + 1;

    /// <summary>
    /// The spot looked at closely and its zoom, the same for every Photo. It raises its own Changed. To keep it when a
    /// new review state replaces this one, pass it on: <c>new ReviewState(...) { Loupe = old.Loupe }</c>.
    /// </summary>
    public Loupe Loupe { get; init; } = new();

    /// <summary>Raised after every call that changed what the screen shows.</summary>
    public event EventHandler? Changed;

    /// <summary>F1 / Up. Crosses into the previous Sequence; does nothing on the first Photo of the Session.</summary>
    public void PreviousPhoto() => GoTo(Current - 1);

    /// <summary>F2 / Down. Crosses into the next Sequence; does nothing on the last Photo of the Session.</summary>
    public void NextPhoto() => GoTo(Current + 1);

    /// <summary>
    /// F7 / Left. Inside a Sequence, goes back to its first Photo; on its first Photo, to the first Photo of the
    /// Sequence before (like the "previous track" button of a player, as accepted in the prototype).
    /// Does nothing on the first Photo of the Session.
    /// </summary>
    public void PreviousSequence()
    {
        var sequence = CurrentSequence;
        if (Current != sequence.Start) GoTo(sequence.Start);
        else if (CurrentSequenceIndex > 0) GoTo(Sequences[CurrentSequenceIndex - 1].Start);
    }

    /// <summary>F8 / Right. Goes to the first Photo of the next Sequence; does nothing in the last Sequence.</summary>
    public void NextSequence()
    {
        if (CurrentSequenceIndex + 1 < Sequences.Count) GoTo(Sequences[CurrentSequenceIndex + 1].Start);
    }

    /// <summary>Makes the Photo at <paramref name="index"/> current. Outside the Session, or already current, nothing happens.</summary>
    public void GoTo(int index)
    {
        if (index < 0 || index >= Photos.Count || index == Current) return;
        Direction = Math.Sign(index - Current);
        Current = index;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
