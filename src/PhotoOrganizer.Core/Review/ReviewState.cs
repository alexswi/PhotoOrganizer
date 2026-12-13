using System.Data.Common;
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
/// the actions made since this review was opened (in memory only), except a Del that sent a file to the Recycle Bin,
/// which cannot be undone (<see cref="Recycle"/>); an undo goes through <c>Apply</c> with the old values.
/// </remarks>
public sealed class ReviewState
{
    readonly int[] sequenceOf;   // Sequence index of each Photo
    readonly Decision[] decisions;   // decision on each Photo, by position
    readonly IReviewStore? store;
    readonly Func<long, RecycleResult>? recycle;
    readonly HashSet<long> copied;   // ids of the Photos with a Copy in the Output folder
    readonly HashSet<long> recycled = [];   // ids of the Photos of which Del sent a file to the Recycle Bin in this review
    readonly HashSet<long> noFileLeft;   // ids of the Photos that were Rejected with no Copy left when the review opened
    readonly List<ReviewPhoto> photos;   // what Photos shows; a recycled Photo's entry loses the Copies that went
    readonly Stack<DecisionAction> history = new();   // decision actions made in this review that can be undone, the last on top; F9 pops

    /// <param name="session">The Session under review.</param>
    /// <param name="photos">Its Photos, in any order; they are put in capture order here.</param>
    /// <param name="start">Position of the Photo to open on; brought inside the Session if outside.</param>
    /// <param name="decisions">The decisions already made, by Photo id; a Photo not in it is Undecided.</param>
    /// <param name="store">Saves every decision and move as it is made; without one they are kept in memory only.</param>
    /// <param name="startPhoto">Id of the Photo to open on, in place of <paramref name="start"/>; ignored if it is not in the Session.</param>
    /// <param name="copied">Ids of the Photos that have a Copy in the Output folder; those that are Kept are locked (<see cref="IsCopied"/>).</param>
    /// <param name="noFileLeft">
    /// Ids of the Photos that are Rejected and have no Copy left, such as those whose files Del or Clean-up sent to the
    /// Recycle Bin; they are locked (<see cref="HasNoFileLeft"/>).
    /// </param>
    /// <param name="recycle">
    /// Del's work on the files, as <see cref="PhotoLibrary.RecyclePhoto"/> does it: marks the Photo Rejected and sends to
    /// the Recycle Bin the files Clean-up would remove. Without it, Del is only a reject.
    /// </param>
    public ReviewState(SessionSummary session, IEnumerable<ReviewPhoto> photos, int start = 0,
        IReadOnlyDictionary<long, Decision>? decisions = null, IReviewStore? store = null, long? startPhoto = null,
        IEnumerable<long>? copied = null, IEnumerable<long>? noFileLeft = null, Func<long, RecycleResult>? recycle = null)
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
        this.recycle = recycle;
        this.copied = [.. copied ?? []];
        this.noFileLeft = [.. noFileLeft ?? []];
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
    /// True for a Photo of which Del sent at least one file to the Recycle Bin in this review: it stays Rejected, since
    /// that file is gone, so no key changes its decision, undo included. Shown with the Copies it has left, if any.
    /// </summary>
    public bool IsRecycled(int index) => recycled.Contains(Photos[index].Id);

    /// <summary>
    /// True for a Photo that was Rejected with no Copy left when the review opened, such as one whose files Del or
    /// Clean-up sent to the Recycle Bin earlier: there is nothing to keep, so it is locked. Unlike
    /// <see cref="IsRecycled"/>, this holds in every review of the Session opened since, after a split or a Finish too,
    /// until a scan finds a Copy of it again.
    /// </summary>
    public bool HasNoFileLeft(int index) => noFileLeft.Contains(Photos[index].Id);

    /// <summary>
    /// A Photo whose decision no key changes, undo included: copied (<see cref="IsCopied"/>), recycled
    /// (<see cref="IsRecycled"/>) or Rejected with no file left (<see cref="HasNoFileLeft"/>). On one, F3, F4 and F5 do
    /// nothing at all, not even move on; Del on a recycled one tries again to send what stayed.
    /// </summary>
    public bool IsLocked(int index) => IsCopied(index) || IsRecycled(index) || HasNoFileLeft(index);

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
    /// Del. Recycle: marks the current Photo Rejected, sends to the Recycle Bin those of its files that Clean-up would
    /// remove (through the <c>recycle</c> the review was opened with), then goes to the next Photo as F4 does. Once any
    /// file has gone, the mark is not an action to undo, and the Photo is locked (<see cref="IsRecycled"/>); when no Copy
    /// is left it stays locked in later reviews too (<see cref="HasNoFileLeft"/>). When no file went (all on a memory
    /// card, say), it was only a reject, and F9 undoes it as one. What could not go stays for Clean-up, and pressing Del
    /// on the Photo again tries again. On a copied Photo, or one the library refuses (Developed), it does nothing at all.
    /// </summary>
    /// <returns>
    /// What was recycled, or null when nothing was tried (a copied or refused Photo, or a review without a recycle). When
    /// the files could not be recycled at all (no Recycle Bin, say), the Photo is still Rejected and the result says why
    /// in <see cref="RecycleResult.Failure"/>.
    /// </returns>
    /// <remarks>
    /// The files are recycled first, then the mark is saved: the library has already saved it as Rejected, and a Photo
    /// the library refuses is left exactly as it was. Once a file has gone nothing comes out of this call (a failure to
    /// save the position is told in <see cref="RecycleResult.Failure"/>); before that, only a failure to save the mark
    /// or the position does, as from F4.
    /// </remarks>
    public RecycleResult? Recycle()
    {
        if (IsCopied(Current)) return null;
        int at = Current, then = Math.Min(Current + 1, Photos.Count - 1);
        var photo = CurrentPhoto;
        RecycleResult? result = null;
        if (recycle != null)
        {
            try
            {
                result = recycle(photo.Id);
            }
            catch (RecycleRefusedException)
            {
                return null;
            }
            // Thrown only before any file went (the library reports files that went in the result), so nothing was sent.
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or DbException)
            {
                result = RecycleResult.NothingSent(photo.Id, failure: e.Message);
            }
        }
        if (result is { Recycled.Count: > 0 } went)
        {
            // A file is gone: the Photo is Rejected (the library saved it so) and locked, with nothing to undo.
            recycled.Add(photo.Id);
            decisions[at] = Decision.Rejected;
            photos[at] = photo with { Copies = photo.Copies.Where(c => !went.Recycled.Contains(c.Path, StringComparer.OrdinalIgnoreCase)).ToList() };
            try
            {
                if (then != at) store?.SavePosition(Photos[then].Id);
            }
            catch (Exception e) when (e is DbException or IOException)
            {
                // The files and the mark are already settled; only the place in the review is lost, so it is told, not thrown.
                result = went with { Failure = $"{(went.Failure is null ? "" : went.Failure + " ")}The place in the review was not saved: {e.Message}" };
            }
        }
        else if (Apply(new DecisionAction(photo.Id, [Change(at, Decision.Rejected)]), then) is { } applied) history.Push(applied);
        else if (then != at) store?.SavePosition(Photos[then].Id);
        MoveTo(then);
        Direction = +1;
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    DecisionChange Change(int index, Decision to) => new(Photos[index].Id, decisions[index], to);

    /// <summary>
    /// A decision key: the changes are made as one action from the current Photo, then the review moves on to
    /// <paramref name="then"/>, travelling forward. When every change leaves a decision as it was, it only moves on.
    /// </summary>
    void Decide(IReadOnlyList<DecisionChange> changes, int then)
    {
        if (IsLocked(Current)) return;   // a decision key does nothing at all on a locked Photo, not even move on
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
    /// <see cref="Changed"/>. Changes that leave a decision as it was are dropped, and so are changes to a locked Photo
    /// (<see cref="IsLocked"/>), whatever key is pressed (F3/F4/F5, F9 and Del alike). Returns what was applied, which
    /// is what undo reverses, or null when no change was left (then nothing is saved).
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
