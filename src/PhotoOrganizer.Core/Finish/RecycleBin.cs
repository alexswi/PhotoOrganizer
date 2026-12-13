namespace PhotoOrganizer.Core;

/// <summary>
/// Where Clean-up and Recycle send the files they remove: the Recycle Bin, so the photographer still has a way back (ADR 0003).
/// The one place that removes a file of the photographer's. The real one is the app's (it lives in
/// <c>PhotoOrganizer.App</c>, out of reach of tests); tests pass a stand-in that records what would be removed
/// (spec: "Testing Decisions").
/// </summary>
public interface IRecycleBin
{
    /// <summary>
    /// Sends the file at <paramref name="path"/> (a full path) to the Recycle Bin. Throws when it cannot: the file is
    /// then still where it was. Never deletes a file for good.
    /// </summary>
    void Send(string path);
}
