namespace PhotoOrganizer.Core.Review;

/// <summary>
/// The photographer's decision on a Photo. It belongs to the Photo, not to a Copy, and touches no file (ADR 0003); only
/// Recycle (Del), which also rejects, removes files at once.
/// The numbers are what the library stores.
/// </summary>
public enum Decision
{
    Undecided = 0,
    Kept = 1,
    Rejected = 2,
}

/// <summary>One Photo's decision going from <paramref name="From"/> to <paramref name="To"/>.</summary>
public sealed record DecisionChange(long PhotoId, Decision From, Decision To);

/// <summary>
/// What one decision key did: every Photo it changed (one for F3/F4, a whole Sequence for F5), and the Photo the
/// photographer was on when making it. Undo reverses one action as one step and goes back to <paramref name="MadeOn"/>.
/// </summary>
public sealed record DecisionAction(long MadeOn, IReadOnlyList<DecisionChange> Changes);

/// <summary>How many Photos of a Session are Kept, Rejected and Undecided.</summary>
public sealed record DecisionCounts(int Kept, int Rejected, int Undecided);
