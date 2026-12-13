namespace PhotoOrganizer.Core.Review;

/// <summary>
/// Where a review saves what the photographer does, as it happens. <see cref="PhotoLibrary.OpenReview"/> hands the
/// review one that writes to the library; a review built without one keeps everything in memory (pure-logic tests).
/// </summary>
/// <remarks>Called on the screen's thread, before the review changes what it shows: if saving throws, nothing changed.</remarks>
public interface IReviewStore
{
    /// <summary>Saves every change of one decision action, and the Photo the review goes to after it (by Photo id), at once.</summary>
    void SaveDecisions(DecisionAction action, long position);

    /// <summary>Remembers the Photo the review is on (by Photo id), so the Session opens there next time.</summary>
    void SavePosition(long photoId);

    /// <summary>
    /// Recycle (Del): sends to the Recycle Bin the files of the Photo, already saved as Rejected, that Clean-up would
    /// remove, as <see cref="PhotoLibrary.RecyclePhoto"/> does. Throws when nothing can be recycled at all (no Recycle Bin).
    /// </summary>
    RecycleResult Recycle(long photoId);
}
