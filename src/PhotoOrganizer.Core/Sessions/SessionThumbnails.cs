namespace PhotoOrganizer.Core.Sessions;

/// <summary>Which Photos a row of the Session list shows. Pure logic.</summary>
static class SessionThumbnails
{
    /// <summary>
    /// Up to <paramref name="count"/> of <paramref name="items"/>, evenly spaced from the first to the last, in their order;
    /// all of them when there are no more than <paramref name="count"/>.
    /// </summary>
    public static IReadOnlyList<T> Spread<T>(IReadOnlyList<T> items, int count)
    {
        if (items.Count <= count) return items;
        if (count == 1) return [items[0]];
        return Enumerable.Range(0, count)
            .Select(i => items[(int)Math.Round(i * (items.Count - 1) / (double)(count - 1), MidpointRounding.AwayFromZero)])
            .ToList();
    }
}
