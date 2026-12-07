using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Core.Sessions;

/// <summary>
/// How far along a Session is, as its row in the Session list says it (<see cref="PhotoLibrary.SessionStates"/>). Only
/// the Photos it offers for review count: Developed ones do not.
/// </summary>
public enum SessionState
{
    /// <summary>Every Photo is Undecided.</summary>
    NotStarted,

    /// <summary>
    /// At least one Photo is judged, and Finish still has something to do: some are Undecided, some Kept ones are not
    /// copied to the Output folder, or Finish was never run.
    /// </summary>
    InReview,

    /// <summary>Finish has been run, nothing is Undecided, every Kept Photo is copied, and Clean-up still has files to remove.</summary>
    CleanUpWaiting,

    /// <summary>The same, and Clean-up has nothing left to remove.</summary>
    CleanedUp,
}

/// <summary>The spec's table of Session states, in its order: the first row that holds wins.</summary>
static class SessionStateRule
{
    /// <param name="counts">The Photos offered for review, by decision.</param>
    /// <param name="finished">Finish has been run on the Session (it copied everything it planned).</param>
    /// <param name="everyKeptPhotoCopied">Whether every Kept Photo has a Copy in the Output folder; only asked when the answer matters.</param>
    /// <param name="hasFilesToRemove">Asks Clean-up whether it still has files to remove; only asked when the answer matters.</param>
    public static SessionState Of(DecisionCounts counts, bool finished, Func<bool> everyKeptPhotoCopied, Func<bool> hasFilesToRemove)
    {
        if (counts.Kept + counts.Rejected == 0) return SessionState.NotStarted;
        if (counts.Undecided > 0 || !finished || !everyKeptPhotoCopied()) return SessionState.InReview;
        return hasFilesToRemove() ? SessionState.CleanUpWaiting : SessionState.CleanedUp;
    }
}
