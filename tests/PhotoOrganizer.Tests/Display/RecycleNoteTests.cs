using PhotoOrganizer.Core.Display;
using PhotoOrganizer.Core.Finish;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.Tests.Display;

/// <summary>The note over the photo after Del: what went to the Recycle Bin, and what stayed and why.</summary>
public class RecycleNoteTests
{
    static RecycleResult Result(int recycled = 0, int sidecars = 0, IReadOnlyList<CopyLeftAlone>? leftAlone = null,
        IReadOnlyList<CopyOutOfReach>? outOfReach = null, IReadOnlyList<CopyNotRemoved>? notRemoved = null, string? failure = null) =>
        new(1, Enumerable.Range(0, recycled).Select(i => $@"D:\{i}.CR3").ToList(), sidecars, 0,
            leftAlone ?? [], outOfReach ?? [], notRemoved ?? [], failure);

    [Fact]
    public void One_file_that_went_alone_is_named()
    {
        Assert.Equal("X.CR3 was sent to the Recycle Bin.", RecycleNote.Of("X.CR3", Result(recycled: 1)));
    }

    [Fact]
    public void Several_files_and_their_sidecars_are_counted()
    {
        Assert.Equal("X.CR3: 2 files and 1 Sidecar sent to the Recycle Bin.", RecycleNote.Of("X.CR3", Result(recycled: 2, sidecars: 1)));
        Assert.Equal("X.CR3: 1 file and 3 Sidecars sent to the Recycle Bin.", RecycleNote.Of("X.CR3", Result(recycled: 1, sidecars: 3)));
    }

    [Fact]
    public void Nothing_sent_says_the_photo_is_still_rejected_and_why_when_it_failed()
    {
        Assert.Equal("X.CR3 is rejected; nothing was sent to the Recycle Bin.", RecycleNote.Of("X.CR3", Result()));
        Assert.Equal("X.CR3 is rejected, but nothing was sent to the Recycle Bin: No bin.",
            RecycleNote.Of("X.CR3", Result(failure: "No bin.")));
    }

    [Fact]
    public void What_stayed_is_listed_each_with_why()
    {
        var note = RecycleNote.Of("X.CR3", Result(recycled: 1,
            leftAlone: [new(1, @"E:\DCIM\X.CR3", LeftAloneReason.MemoryCard)],
            outOfReach: [new(1, @"F:\X.CR3")]));

        Assert.Equal(
            "X.CR3 was sent to the Recycle Bin.\n" +
            @"E:\DCIM\X.CR3 stays (on a memory card)." + "\n" +
            @"F:\X.CR3 cannot be found now, so the other Copies stay too; Del again once it is back, or Clean-up, can take them.",
            note);
    }

    [Fact]
    public void A_stop_after_files_went_says_so_after_what_went()
    {
        var note = RecycleNote.Of("X.CR3", Result(recycled: 1, failure: "The shell stopped."));

        Assert.Equal("X.CR3 was sent to the Recycle Bin.\nThen something failed, and any file not yet sent stays: The shell stopped.", note);
    }

    [Fact]
    public void Past_three_files_that_stayed_the_rest_are_counted()
    {
        var notRemoved = Enumerable.Range(0, 5).Select(i => new CopyNotRemoved(1, $@"D:\{i}.CR3", "It changed.")).ToList();

        var lines = RecycleNote.Of("X.CR3", Result(notRemoved: notRemoved)).Split('\n');

        Assert.Equal(1 + RecycleNote.StayedShown + 1, lines.Length);
        Assert.Equal("…and 2 more.", lines[^1]);
    }

    [Theory]
    [InlineData(LeftAloneReason.MemoryCard, "on a memory card")]
    [InlineData(LeftAloneReason.DevelopedFolder, "in a Developed folder")]
    [InlineData(LeftAloneReason.OutputFolder, "in the output folder")]
    [InlineData(LeftAloneReason.DevelopedPhoto, "a Developed photo")]
    [InlineData(LeftAloneReason.OutsideSources, "outside the Sources")]
    public void Every_reason_a_copy_is_left_alone_has_its_words(LeftAloneReason reason, string words)
    {
        Assert.Equal(words, RecycleNote.WhyLeftAlone(reason));
    }
}
