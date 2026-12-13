using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Core.Storage;

/// <summary>Saves what happens in the review of one Session into the library, as it happens.</summary>
sealed class LibraryReviewStore(SqliteConnection db, long sessionId, Func<long, RecycleResult> recycle) : IReviewStore
{
    public RecycleResult Recycle(long photoId) => recycle(photoId);

    public void SaveDecisions(DecisionAction action, long position)
    {
        using var tx = db.BeginTransaction();
        foreach (var change in action.Changes)
            db.Execute(tx, "UPDATE photos SET state = $state WHERE id = $id", ("$state", (int)change.To), ("$id", change.PhotoId));
        SavePosition(tx, position);
        tx.Commit();
    }

    public void SavePosition(long photoId) => SavePosition(null, photoId);

    void SavePosition(SqliteTransaction? tx, long photoId) =>
        db.Execute(tx, "UPDATE sessions SET review_photo_id = $photo WHERE id = $session", ("$photo", photoId), ("$session", sessionId));

    /// <summary>The Photo the review of the Session was last left on, or null if it was never reviewed.</summary>
    public static long? PositionOf(SqliteConnection db, long sessionId) =>
        db.Scalar(null, "SELECT review_photo_id FROM sessions WHERE id = $session", ("$session", sessionId)) is { } id ? Convert.ToInt64(id) : null;
}
