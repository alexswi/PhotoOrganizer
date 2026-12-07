namespace PhotoOrganizer.Core.Grouping;

/// <summary>A Session cut in two: the Photos that stay in it and the ones that move to the new Session, each in capture order.</summary>
public sealed record SessionCut<T>(IReadOnlyList<T> Stay, IReadOnlyList<T> Move);

/// <summary>
/// Splits a Session at the Photo the photographer is looking at. Pure logic: no disk, no database, no screen.
/// Sequences are computed inside a Session, so a cut inside a Sequence leaves one Sequence on each side.
/// </summary>
public static class SessionSplit
{
    /// <summary>
    /// Cuts <paramref name="photos"/>, which must be in the review's order (capture time, then Photo id), at
    /// <paramref name="current"/>: that Photo and every later one move to a new Session. Null on the first Photo,
    /// where there is nothing before it to keep, and for a position outside the Session.
    /// </summary>
    public static SessionCut<T>? At<T>(IReadOnlyList<T> photos, int current) =>
        current <= 0 || current >= photos.Count
            ? null
            : new SessionCut<T>(photos.Take(current).ToList(), photos.Skip(current).ToList());
}
