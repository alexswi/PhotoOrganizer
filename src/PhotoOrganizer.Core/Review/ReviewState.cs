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
/// <see cref="IReviewStore"/> before it is shown; the current Photo is saved on every move. The undo history holds
/// the actions made since this review was opened (in memory only); an undo goes through <c>Apply</c> with the old values.
/// </remarks>
public sealed class ReviewState
{
    readonly int[] sequenceOf;   // Sequence index of each Photo
    readonly Decision[] decisions;   // decision on each Photo, by position
    readonly IReviewStore? store;
    readonly HashSet<long> copied;   // ids of the Photos with a Copy in the Output folder
    readonly HashSet<long> recycled = [];   // ids of the Photos whose files Del sent to the Recycle Bin in this review
    readonly List<ReviewPhoto> photos;   // what Photos shows; a recycled Photo's entry loses the Copies that went
    readonly Stack<DecisionAction> history = new();   // decision actions made in this review, the last on top; F9 pops

    /// <param name="session">The Session under review.</param>
    /// <param name="photos">Its Photos, in any order; they are put in capture order here.</param>
    /// <param name="start">Position of the Photo to open on; brought inside the Session if outside.</param>
    /// <param name="decisions">The decisions already made, by Photo id; a Photo not in it is Undecided.</param>
    /// <param name="store">Saves every decision and move as it is made; without one they are kept in memory only.</param>
    /// <param name="startPhoto">Id of the Photo to open on, in place of <paramref name="start"/>; ignored if it is not in the Session.</param>
    /// <param name="copied">Ids of the Photos that have a Copy in the Output folder; those that are Kept are locked (<see cref="IsCopied"/>).</param>
    public ReviewState(SessionSummary session, IEnumerable<ReviewPhoto> photos, int start = 0,
        IReadOnlyDictionary<long, Decision>? decisions = null, IReviewStore? store = null, long? startPhoto = null,
        IEnumerable<long>? copied = null)
    {
        Session = session;
        // Ties in capture time are broken by Photo id, so the order is the same every time the Session is opened.
        this.photos = photos.OrderBy(p => p.CaptureTime).ThenBy(p => p.Id).ToList();
        Photos = this.photos;
        if (Photos.Count == 0) throw new ArgumentException("A Session under review has at least one Photo.", nameof(photos));
        Sequences = Grouping.Sequences.Split(Photos, p => p.CaptureTime, p => p.Camera);
        sequenceOf = new int[Photos.Count];
        for (int s = 0; s < Sequences.Count; s++)
            for (int i = Sequences[s].Start; i < Sequences[s].End; i++) sequenceOf[i] = s;
        this.decisions = Photos.Select(p => decisions?.GetValueOrDefault(p.Id) ?? Decision.Undecided).ToArray();
        this.store = store;
        this.copied = [.. copied ?? []];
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

    /// <summary>
    /// True for a Kept Photo that Finish has copied to the Output folder: it is shown as copied and its decision is
    /// locked, so that the library always matches what is in the Output folder. No key changes it, undo included.
    /// </summary>
    public bool IsCopied(int index) => decisions[index] == Decision.Kept && copied.Contains(Photos[index].Id);

    /// <summary>
    /// True for a Photo whose files Del sent to the Recycle Bin in this review: it stays Rejected, since its files are
    /// gone, so no key changes its decision, undo included. Shown in the review with the Copies it has left, if any.
    /// </summary>
    public bool IsRecycled(int index) => recycled.Contains(Photos[index].Id);

    /// <summary>A Photo whose decision no key changes: copied (<see cref="IsCopied"/>) or recycled (<see cref="IsRecycled"/>).</summary>
    bool IsLocked(int index) => IsCopied(index) || IsRecycled(index);

    /// <summary>
    /// Tells an open review that these Photos now have a Copy in the Output folder, as after a Finish. From then on the
    /// Kept ones are locked, and an earlier decision on them can no longer be undone.
    /// </summary>
    public void MarkCopied(IEnumerable<long> photoIds)
    {
        bool added = false;
        foreach (var id in photoIds) added |= copied.Add(id);
        if (added) Changed?.Invoke(this, EventArgs.Empty);
    }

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
    /// F7 / Left. Goes to the first Photo of the Sequence before, from anywhere in the current one; does nothing in the
    /// first Sequence.
    /// </summary>
    public void PreviousSequence()
    {
        if (CurrentSequenceIndex > 0) GoTo(Sequences[CurrentSequenceIndex - 1].Start);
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
    void DecideCurrent(Decision decision) =>
        Decide([Change(Current, decision)], then: Math.Min(Current + 1, Photos.Count - 1));

    /// <summary>
    /// F5. Marks the current Photo Kept and every other Photo of its Sequence Rejected, whatever they were, as one
    /// action, then goes to the first Photo of the next Sequence (in the last Sequence, to the last Photo of the Session).
    /// </summary>
    public void KeepThisRejectRest()
    {
        var sequence = CurrentSequence;
        var changes = Enumerable.Range(sequence.Start, sequence.Count)
            .Select(i => Change(i, i == Current ? Decision.Kept : Decision.Rejected)).ToList();
        Decide(changes, then: Math.Min(sequence.End, Photos.Count - 1));
    }

    /// <summary>
    /// Del. Recycle: marks the current Photo Rejected, has the store send to the Recycle Bin those of its files that
    /// Clean-up would remove (<see cref="IReviewStore.Recycle"/>), then goes to the next Photo as F4 does. Once any file
    /// has gone, the mark is not an action to undo, and the Photo is locked for as long as this review is open
    /// (<see cref="IsRecycled"/>). When no file went (all on a memory card, say), it was only a reject, and F9 undoes it
    /// as one. What could not go stays for Clean-up, and pressing Del on the Photo again tries again. On a copied Photo
    /// it does nothing at all.
    /// </summary>
    /// <returns>What was recycled, or null when nothing was tried (a copied Photo, or a review without a store).</returns>
    /// <remarks>
    /// If the store throws after the Rejected mark is saved, the review still shows the mark and moves on, then the
    /// exception comes out of this call for the screen to report.
    /// </remarks>
    public RecycleResult? Recycle()
    {
        if (IsCopied(Current)) return null;
        int at = Current, then = Math.Min(Current + 1, Photos.Count - 1);
        var photo = CurrentPhoto;
        var applied = Apply(new DecisionAction(photo.Id, [Change(at, Decision.Rejected)]), then);
        if (applied is null && then != at) store?.SavePosition(Photos[then].Id);
        RecycleResult? result = null;
        try
        {
            result = store?.Recycle(photo.Id);
        }
        finally
        {
            if (result is { Recycled.Count: > 0 } went)
            {
                recycled.Add(photo.Id);
                photos[at] = photo with { Copies = photo.Copies.Where(c => !went.Recycled.Contains(c.Path, StringComparer.OrdinalIgnoreCase)).ToList() };
            }
            else if (applied != null) history.Push(applied);
            MoveTo(then);
            Direction = +1;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    DecisionChange Change(int index, Decision to) => new(Photos[index].Id, decisions[index], to);

    /// <summary>
    /// A decision key: the changes are made as one action from the current Photo, then the review moves on to
    /// <paramref name="then"/>, travelling forward. When every change leaves a decision as it was, it only moves on.
    /// </summary>
    void Decide(IReadOnlyList<DecisionChange> changes, int then)
    {
        if (IsCopied(Current)) return;   // a decision key does nothing at all on a copied Photo, not even move on
        if (Apply(new DecisionAction(CurrentPhoto.Id, changes), then) is { } applied) history.Push(applied);
        else
        {
            if (then == Current) return;
            store?.SavePosition(Photos[then].Id);
        }
        MoveTo(then);
        Direction = +1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// F9. Undoes the last decision action as one step (one F3, F4 or a whole F5): every Photo it changed gets back
    /// the decision it had before, and the review returns to the Photo the action was made on. Pressed again, it
    /// undoes the action before. With nothing left to undo it does nothing.
    /// </summary>
    public void Undo()
    {
        if (!history.TryPeek(out var last)) return;
        var back = last with { Changes = last.Changes.Select(c => c with { From = c.To, To = c.From }).ToList() };
        int madeOn = IndexOf(last.MadeOn);
        if (Apply(back, then: madeOn) is null && madeOn != Current) store?.SavePosition(last.MadeOn);
        history.Pop();   // only once saved: if saving throws, the action can still be undone
        MoveTo(madeOn);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The one way decisions change, for decision keys and undo alike: the action and the Photo the review goes to
    /// <paramref name="then"/> are saved first, then the decisions are set here; the caller moves and raises
    /// <see cref="Changed"/>. Changes that leave a decision as it was are dropped, and so are changes to a copied or
    /// recycled Photo (<see cref="IsLocked"/>), whatever key is pressed (F3/F4/F5, F9 and Del alike). Returns what was applied, which is what
    /// undo reverses, or null when no change was left (then nothing is saved).
    /// </summary>
    DecisionAction? Apply(DecisionAction action, int then)
    {
        var changes = action.Changes.Where(c => c.From != c.To && !IsLocked(IndexOf(c.PhotoId))).ToList();
        if (changes.Count == 0) return null;
        var applied = action with { Changes = changes };
        store?.SaveDecisions(applied, Photos[then].Id);
        foreach (var change in changes) decisions[IndexOf(change.PhotoId)] = change.To;
        return applied;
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
