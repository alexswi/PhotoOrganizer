namespace PhotoOrganizer.Core.Grouping;

/// <summary>A Session the app proposes: the Photos of one shooting day, in capture order.</summary>
public sealed record ProposedSession<T>(DateOnly Day, IReadOnlyList<T> Photos);

/// <summary>
/// Proposes Sessions from capture times. Pure logic: no disk, no database, no screen.
/// A capture time is the camera's own wall-clock time; it is never shifted or corrected,
/// so a Photo from a camera with a wrong clock lands under the date it carries.
/// </summary>
public static class SessionProposal
{
    /// <summary>One Session per calendar day of capture time, newest day first.</summary>
    public static IReadOnlyList<ProposedSession<T>> ByShootingDay<T>(IEnumerable<T> photos, Func<T, DateTime> captureTime) =>
        photos
            .OrderBy(captureTime)
            .GroupBy(p => DateOnly.FromDateTime(captureTime(p)))
            .OrderByDescending(g => g.Key)
            .Select(g => new ProposedSession<T>(g.Key, g.ToList()))
            .ToList();
}
