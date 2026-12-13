using System.Globalization;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Core.Display;

/// <summary>
/// The note the review shows over the photo after Del (Recycle): what went to the Recycle Bin, and what stayed and why.
/// Pure text: the screen shows it until another key is pressed.
/// </summary>
public static class RecycleNote
{
    /// <summary>At most this many of the files that stayed are named; the rest are counted.</summary>
    public const int StayedShown = 3;

    /// <summary>The note for <paramref name="result"/>, the Del on the Photo shown as <paramref name="name"/>.</summary>
    public static string Of(string name, RecycleResult result)
    {
        var went = result.Recycled.Count switch
        {
            0 when result.Failure != null => $"{name} is rejected, but nothing was sent to the Recycle Bin: {result.Failure}",
            0 => $"{name} is rejected; nothing was sent to the Recycle Bin.",
            1 when result.SidecarsRecycled == 0 => $"{name} was sent to the Recycle Bin.",
            int n => $"{name}: {Files(n)}{(result.SidecarsRecycled > 0 ? $" and {Sidecars(result.SidecarsRecycled)}" : "")} sent to the Recycle Bin.",
        };
        var stayed = new List<string>();
        // Files went, then something failed: any file not yet tried stays, for Del again or Clean-up.
        if (result.Recycled.Count > 0 && result.Failure != null) stayed.Add($"Then something failed, and any file not yet sent stays: {result.Failure}");
        stayed.AddRange(result.LeftAlone.Select(c => $"{c.Path} stays ({WhyLeftAlone(c.Reason)})."));
        stayed.AddRange(result.OutOfReach.Select(c =>
            $"{c.Path} cannot be found now, so the other Copies stay too; Del again once it is back, or Clean-up, can take them."));
        stayed.AddRange(result.NotRemoved.Select(c => $"{c.Path} stays: {c.Reason}"));
        if (stayed.Count == 0) return went;
        var shown = string.Join("\n", stayed.Take(StayedShown));
        return stayed.Count > StayedShown
            ? $"{went}\n{shown}\n…and {(stayed.Count - StayedShown).ToString("N0", CultureInfo.InvariantCulture)} more."
            : $"{went}\n{shown}";

        static string Files(int n) => n == 1 ? "1 file" : string.Create(CultureInfo.InvariantCulture, $"{n:N0} files");
        static string Sidecars(int n) => n == 1 ? "1 Sidecar" : string.Create(CultureInfo.InvariantCulture, $"{n:N0} Sidecars");
    }

    /// <summary>Why Clean-up, and so Recycle, never takes a Copy, in the note's words.</summary>
    public static string WhyLeftAlone(LeftAloneReason reason) => reason switch
    {
        LeftAloneReason.MemoryCard => "on a memory card",
        LeftAloneReason.DevelopedFolder => "in a Developed folder",
        LeftAloneReason.OutputFolder => "in the output folder",
        LeftAloneReason.DevelopedPhoto => "a Developed photo",
        LeftAloneReason.OutsideSources => "outside the Sources",
        _ => "left alone by Clean-up",
    };
}
