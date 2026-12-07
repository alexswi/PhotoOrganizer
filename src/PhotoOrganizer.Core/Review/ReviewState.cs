using PhotoOrganizer.Core.Grouping;

namespace PhotoOrganizer.Core.Review;

/// <summary>
/// Everything the review screen shows that is not pixels: the Session's Photos in capture order, its Sequences,
/// the current Photo, the direction of travel and the decision on every Photo. No screen code: every key of the
/// review is one call here, and the screen redraws on <see cref="Changed"/>.
/// </summary>
/// <remarks>
/// Not thread-safe: the screen calls it from its own thread only.
/// Calls that change nothing (a step past either end of the Session) do not raise <see cref="Changed"/>.
/// Every decision goes through one path (<c>Apply</c>) as a <see cref="DecisionAction"/>, saved to the
/// <see cref="IReviewStore"/> before it is shown; the current Photo is saved on every move.
/// </remarks>
public sealed class ReviewState
{
    readonly int[] sequenceOf;   // Sequence index of each Photo
    readonly Decision[] decisions;   // decision on each Photo, by position
    readonly IReviewStore? store;

    /// <param name="session">The Session under review.</param>
    /// <param name="photos">Its Photos, in any order; they are put in capture order here.</param>
    /// <param name="start">Position of the Photo to open on; brought inside the Session if outside.</param>
    /// <param name="decisions">The decisions already made, by Photo id; a Photo not in it is Undecided.</param>
    /// <param name="store">Saves every decision and move as it is made; without one they are kept in memory only.</param>
    /// <param name="startPhoto">Id of the Photo to open on, in place of <paramref name="start"/>; ignored if it is not in the Session.</param>
    public ReviewState(SessionSummary session, IEnumerable<ReviewPhoto> photos, int start = 0,
        IReadOnlyDictionary<long, Decision>? decisions = null, IReviewStore? store = null, long? startPhoto = null)
    {
        Session = session;
        // Ties in capture time are broken by Photo id, so the order is the same every time the Session is opened.
        Photos = photos.OrderBy(p => p.CaptureTime).ThenBy(p => p.Id).ToList();
        if (Photos.Count == 0) throw new ArgumentException("A Session under review has at least one Photo.", nameof(photos));
        Sequences = Grouping.Sequences.Split(Photos, p => p.CaptureTime, p => p.Camera);
        sequenceOf = new int[Photos.Count];
        for (int s = 0; s < Sequences.Count; s++)
            for (int i = Sequences[s].Start; i < Sequences[s].End; i++) sequenceOf[i] = s;
        this.decisions = Photos.Select(p => decisions?.GetValueOrDefault(p.Id) ?? Decision.Undecided).ToArray();
        this.store = store;
        Current = startPhoto is { } id && IndexOf(id) is >= 0 and var at ? at : Math.Clamp(start, 0, Photos.Count - 1);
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
    /// The spot looked at closely and its zoom, the same for every Photo. It raises its own Changed. When a new review
    /// state replaces this one (a split), <see cref="Loupe.CarryOver"/> keeps the spot.
    /// </summary>
    public Loupe Loupe { get; } = new();

    /// <summary>The decision on the Photo at <paramref name="index"/> in <see cref="Photos"/>.</summary>
    public Decision DecisionOf(int index) => decisions[index];

    public Decision CurrentDecision => decisions[Current];

    /// <summary>The Session's counts of Kept, Rejected and Undecided Photos, as the bottom bar shows them.</summary>
    public DecisionCounts Counts => new(
        decisions.Count(d => d == Decision.Kept), decisions.Count(d => d == Decision.Rejected), decisions.Count(d => d == Decision.Undecided));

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
        store?.SavePosition(Photos[index].Id);
        MoveTo(index);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>F3. Marks the current Photo Kept and goes to the next Photo, into the next Sequence after its last one.</summary>
    public void Keep() => DecideCurrent(Decision.Kept);

    /// <summary>F4. Marks the current Photo Rejected and goes to the next Photo, into the next Sequence after its last one.</summary>
    public void Reject() => DecideCurrent(Decision.Rejected);

    /// <summary>
    /// The current Photo gets <paramref name="decision"/>, then the review moves on to the next Photo (on the last
    /// Photo of the Session it stays). Pressing the key of the decision a Photo already has only moves on.
    /// </summary>
    void DecideCurrent(Decision decision)
    {
        int next = Math.Min(Current + 1, Photos.Count - 1);
        var action = new DecisionAction(CurrentPhoto.Id, [new DecisionChange(CurrentPhoto.Id, decisions[Current], decision)]);
        if (!Apply(action, then: next))
        {
            if (next == Current) return;
            store?.SavePosition(Photos[next].Id);
        }
        MoveTo(next);
        Direction = +1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The one way decisions change: the action and the Photo the review goes to <paramref name="then"/> are saved
    /// first, then the decisions are set here; the caller moves and raises <see cref="Changed"/>. Changes that leave
    /// a decision as it was are dropped; when none is left nothing is saved and false is returned.
    /// </summary>
    bool Apply(DecisionAction action, int then)
    {
        var changes = action.Changes.Where(c => c.From != c.To).ToList();
        if (changes.Count == 0) return false;
        store?.SaveDecisions(action with { Changes = changes }, Photos[then].Id);
        foreach (var change in changes) decisions[IndexOf(change.PhotoId)] = change.To;
        return true;
    }

    void MoveTo(int index)
    {
        if (index != Current) Direction = Math.Sign(index - Current);
        Current = index;
    }

    /// <summary>Position in <see cref="Photos"/> of the Photo with this id, or -1 if it is not in the Session.</summary>
    public int IndexOf(long photoId)
    {
        for (int i = 0; i < Photos.Count; i++)
            if (Photos[i].Id == photoId) return i;
        return -1;
    }
}
