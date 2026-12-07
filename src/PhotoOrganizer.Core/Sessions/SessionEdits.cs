using Microsoft.Data.Sqlite;
using PhotoOrganizer.Core.Developed;
using PhotoOrganizer.Core.Grouping;
using PhotoOrganizer.Core.Storage;

namespace PhotoOrganizer.Core.Sessions;

/// <summary>
/// The photographer's changes to Sessions: split, rename and merge.
/// A Session the photographer has changed is never changed back by the proposal: see <see cref="MarkTouched"/>.
/// </summary>
sealed class SessionEdits(SqliteConnection db)
{
    /// <summary>
    /// Moves the Photo <paramref name="photoId"/> and every later Photo of the Session to a new, unnamed Session.
    /// Returns its id, or null when the Photo is the first of its Session that is offered for review (a Developed Photo
    /// taken earlier does not count: the original would keep no Photo to review). Developed Photos are cut by capture
    /// time like the others. Only which Session each Photo is in changes; names and decisions do not.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The Photo is not in that Session.</exception>
    public long? Split(long sessionId, long photoId)
    {
        using var tx = db.BeginTransaction();
        // The review's order: capture time, then Photo id (capture times are stored in a sortable form).
        var photos = db.Query(tx, "SELECT id FROM photos WHERE session_id = $session ORDER BY capture_time, id",
            r => r.GetInt64(0), ("$session", sessionId));
        var current = photos.IndexOf(photoId);
        if (current < 0) throw new KeyNotFoundException($"Photo {photoId} is not in Session {sessionId}.");
        var developed = db.Query(tx, $"SELECT photo_id FROM {DevelopedFolders.PhotosView}", r => r.GetInt64(0)).ToHashSet();
        if (photos.Take(current).All(developed.Contains)) return null;
        if (SessionSplit.At(photos, current) is not { } cut) return null;

        var newSession = Convert.ToInt64(db.Scalar(tx, "INSERT INTO sessions (name, proposed_day) VALUES (NULL, NULL) RETURNING id"));
        foreach (var id in cut.Move)
            db.Execute(tx, "UPDATE photos SET session_id = $session WHERE id = $id", ("$session", newSession), ("$id", id));
        MoveReviewPosition(tx, sessionId, newSession, cut, developed);
        MarkTouched(tx, sessionId);
        tx.Commit();
        return newSession;
    }

    /// <summary>
    /// Names a Session. The name is cleaned and checked by <see cref="SessionName"/>; giving a Session the name it
    /// already has changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The name cannot be part of a folder name; the message says why.</exception>
    /// <exception cref="KeyNotFoundException">There is no such Session.</exception>
    public void Rename(long sessionId, string name)
    {
        if (SessionName.Problem(name) is { } problem) throw new ArgumentException(problem);
        name = SessionName.Clean(name);
        using var tx = db.BeginTransaction();
        var found = db.Query(tx, "SELECT name FROM sessions WHERE id = $id", r => r.IsDBNull(0) ? null : r.GetString(0), ("$id", sessionId));
        if (found.Count == 0) throw new KeyNotFoundException($"There is no Session {sessionId}.");
        if (found[0] == name) return;
        db.Execute(tx, "UPDATE sessions SET name = $name WHERE id = $id", ("$name", name), ("$id", sessionId));
        MarkTouched(tx, sessionId);
        tx.Commit();
    }

    /// <summary>
    /// Merges Session <paramref name="otherId"/> into Session <paramref name="keepId"/>: every Photo of the other one
    /// (Developed ones too) moves into the kept one, and the other one is gone. The kept Session keeps its name, or takes
    /// the other's if it has none, and its remembered review position, or takes the other's if it has none.
    /// Decisions are not touched. The merged Session is no longer finished (#13): Finish has not yet run on the Photos
    /// of both together.
    /// </summary>
    public void Merge(long keepId, long otherId)
    {
        if (keepId == otherId) throw new ArgumentException("A Session cannot be merged with itself.");
        using var tx = db.BeginTransaction();
        db.Execute(tx, """
            UPDATE sessions
            SET name = COALESCE(name, (SELECT name FROM sessions WHERE id = $other)),
                review_photo_id = COALESCE(review_photo_id, (SELECT review_photo_id FROM sessions WHERE id = $other)),
                finished_at = NULL
            WHERE id = $keep
            """, ("$keep", keepId), ("$other", otherId));
        db.Execute(tx, "UPDATE photos SET session_id = $keep WHERE session_id = $other", ("$keep", keepId), ("$other", otherId));
        db.Execute(tx, "DELETE FROM sessions WHERE id = $other", ("$other", otherId));
        MarkTouched(tx, keepId);
        tx.Commit();
    }

    /// <summary>
    /// The remembered review position (#9) follows its Photo: if that Photo moved, the new Session opens on it and
    /// the original Session, whose Photos up to the cut were already gone through, opens on its last Photo offered for
    /// review (there is one: a split that would leave none is refused above).
    /// </summary>
    void MoveReviewPosition(SqliteTransaction tx, long sessionId, long newSession, SessionCut<long> cut, HashSet<long> developed)
    {
        if (db.Scalar(tx, "SELECT review_photo_id FROM sessions WHERE id = $id", ("$id", sessionId)) is not { } remembered
            || !cut.Move.Contains(Convert.ToInt64(remembered))) return;
        db.Execute(tx, "UPDATE sessions SET review_photo_id = $photo WHERE id = $id", ("$photo", remembered), ("$id", newSession));
        db.Execute(tx, "UPDATE sessions SET review_photo_id = $photo WHERE id = $id",
            ("$photo", cut.Stay.Last(id => !developed.Contains(id))), ("$id", sessionId));
    }

    /// <summary>
    /// Marks a Session as changed by the photographer (split, renamed or merged): it stops being the proposed Session of
    /// its shooting day, so a later scan puts new Photos of that day into a Session of their own instead of into it.
    /// A Session is touched exactly when its <c>proposed_day</c> is null; only the proposal sets it.
    /// </summary>
    public void MarkTouched(SqliteTransaction tx, long sessionId) =>
        db.Execute(tx, "UPDATE sessions SET proposed_day = NULL WHERE id = $id", ("$id", sessionId));
}
