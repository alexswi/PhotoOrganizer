using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Sessions;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>What the detail pane beside the Session list shows for the selected Session.</summary>
public class SessionDetailTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    SessionSummary TheSession() => Assert.Single(t.Library.ListSessions());

    SessionDetail Detail() => t.Library.DetailOf(TheSession().Id);

    [Fact]
    public void The_pane_counts_the_photos_sequences_and_decisions_and_names_the_subfolder_it_becomes()
    {
        // Three Sequences: a pair, a single, a triple.
        t.Photo("card/1.CR3", "2025-08-12 06:14:00.0");
        t.Photo("card/2.CR3", "2025-08-12 06:14:00.3");
        t.Photo("card/3.CR3", "2025-08-12 09:00:00");
        t.Photo("card/4.CR3", "2025-08-12 19:02:00.0");
        t.Photo("card/5.CR3", "2025-08-12 19:02:00.2");
        t.Photo("card/6.CR3", "2025-08-12 19:02:00.4");
        t.Library.Scan(t.PathOf("card"));
        t.Library.SetOutputFolder(t.PathOf("out"));
        t.Library.RenameSession(TheSession().Id, "Free Trail");
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();
        review.Reject();
        review.Reject();

        var detail = Detail();

        Assert.Equal("Free Trail", detail.Session.Name);
        Assert.Equal((6, 3), (detail.Session.PhotoCount, detail.SequenceCount));
        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 2, Undecided: 3), detail.Session.Counts);
        Assert.Equal(t.PathOf(@"out\2025-08-12 Free Trail"), detail.Becomes);
    }

    [Fact]
    public void Without_an_output_folder_the_pane_names_no_subfolder()
    {
        t.Photo("card/1.CR3", "2025-08-12 09:00:00");
        t.Library.Scan(t.PathOf("card"));

        Assert.Null(Detail().Becomes);
    }

    /// <summary>Four Sequences of one minute each, a minute apart: s1 has 1 Photo, s2 has 2, s3 has 3, s4 has 1.</summary>
    void FourSequences()
    {
        t.Photo("card/s1a.CR3", "2025-08-12 09:00:00.0");
        t.Photo("card/s2a.CR3", "2025-08-12 09:01:00.0");
        t.Photo("card/s2b.CR3", "2025-08-12 09:01:00.3");
        t.Photo("card/s3a.CR3", "2025-08-12 09:02:00.0");
        t.Photo("card/s3b.CR3", "2025-08-12 09:02:00.3");
        t.Photo("card/s3c.CR3", "2025-08-12 09:02:00.6");
        t.Photo("card/s4a.CR3", "2025-08-12 09:03:00.0");
        t.Library.Scan(t.PathOf("card"));
    }

    /// <summary>Each Sequence shown under "Where you stopped": its number, its Photos with their decisions, and whether the review stopped in it.</summary>
    static string[] Shown(WhereStopped stopped) =>
        stopped.Sequences.Select(s =>
            $"{s.Number}{(s.HoldsStop ? "*" : "")}: " + string.Join(" ", s.Photos.Select(p =>
                Path.GetFileNameWithoutExtension(p.Photo.FileName) + p.Decision switch { Decision.Kept => "+", Decision.Rejected => "-", _ => "" })))
        .ToArray();

    [Fact]
    public void For_a_session_never_opened_the_pane_shows_its_first_sequences()
    {
        FourSequences();

        var stopped = Detail().Stopped;

        Assert.Null(stopped.PhotoId);
        Assert.Equal(["1: s1a", "2: s2a s2b", "3: s3a s3b s3c"], Shown(stopped));
    }

    [Fact]
    public void The_pane_shows_the_sequence_where_the_review_stopped_with_the_ones_before_and_after_and_their_marks()
    {
        FourSequences();
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();       // s1a
        review.Reject();     // s2a
        review.Keep();       // s2b, now on s3a
        review.NextPhoto();  // s3b

        var stopped = t.Reopen().DetailOf(TheSession().Id).Stopped;

        Assert.Equal(review.CurrentPhoto.Id, stopped.PhotoId);
        Assert.Equal(["2: s2a- s2b+", "3*: s3a s3b s3c", "4: s4a"], Shown(stopped));
    }

    [Fact]
    public void Stopped_in_the_first_sequence_there_is_none_before_it()
    {
        FourSequences();
        t.Library.OpenReview(TheSession().Id).Reject();   // s1a, now on s2a

        Assert.Equal(["1: s1a-", "2*: s2a s2b", "3: s3a s3b s3c"], Shown(Detail().Stopped));

        t.Library.OpenReview(TheSession().Id).PreviousPhoto();   // back on s1a

        Assert.Equal(["1*: s1a-", "2: s2a s2b"], Shown(Detail().Stopped));
    }

    [Fact]
    public void Stopped_in_the_last_sequence_there_is_none_after_it()
    {
        FourSequences();
        var review = t.Library.OpenReview(TheSession().Id);
        while (review.Current < review.Photos.Count - 1) review.NextPhoto();

        Assert.Equal(["3: s3a s3b s3c", "4*: s4a"], Shown(Detail().Stopped));
    }

    [Fact]
    public void After_a_split_each_session_shows_where_its_review_now_opens()
    {
        FourSequences();
        var original = TheSession();
        var review = t.Library.OpenReview(original.Id);
        review.NextSequence();
        review.NextSequence();   // on s3a, where the split cuts
        var split = t.Library.SplitSession(original.Id, review.CurrentPhoto.Id)!;

        Assert.Equal(["1: s1a", "2*: s2a s2b"], Shown(t.Library.DetailOf(original.Id).Stopped));
        Assert.Equal(["1*: s3a s3b s3c", "2: s4a"], Shown(t.Library.DetailOf(split.Id).Stopped));
    }

    [Fact]
    public void When_the_photo_it_stopped_on_is_now_developed_the_pane_shows_where_the_review_now_opens()
    {
        t.Photo("card/s1a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/s2a.CR3", "2025-08-12 09:01:00");
        t.Photo("developed/s3a.CR3", "2025-08-12 09:02:00");
        t.Library.Scan(t.PhotosRoot);
        var review = t.Library.OpenReview(TheSession().Id);
        review.NextPhoto();
        review.NextPhoto();   // on s3a
        t.Library.SetDevelopedFolder(t.PathOf("developed"), true);

        var stopped = Detail().Stopped;

        Assert.Equal(t.Library.OpenReview(TheSession().Id).CurrentPhoto.Id, stopped.PhotoId);
        Assert.Equal(["1*: s1a", "2: s2a"], Shown(stopped));
    }

    /// <summary>Each folder under "Where its files are": its path under the photos root, its Photos, and how many of them a folder above already holds.</summary>
    string[] Folders(SessionDetail detail) =>
        detail.Folders.Select(f => $"{Path.GetRelativePath(t.PhotosRoot, f.Path)}: {f.Photos}, {f.RepeatedAbove} repeated").ToArray();

    [Fact]
    public void The_pane_lists_each_folder_holding_copies_of_the_sessions_photos_with_a_count_most_photos_first()
    {
        t.Photo("card/100EOSR5/1.CR3", "2025-08-12 09:00:00", contentSeed: 1);
        t.Photo("card/100EOSR5/2.CR3", "2025-08-12 09:01:00", contentSeed: 2);
        t.Photo("card/100EOSR5/3.CR3", "2025-08-12 09:02:00", contentSeed: 3);
        t.Photo("card/101EOSR5/4.CR3", "2025-08-12 09:03:00", contentSeed: 4);
        t.Photo("other day/5.CR3", "2025-08-20 09:00:00", contentSeed: 5);
        t.Library.Scan(t.PhotosRoot);

        var detail = t.Library.DetailOf(t.Library.ListSessions().Single(s => s.Date == new DateOnly(2025, 8, 12)).Id);

        Assert.Equal([@"card\100EOSR5: 3, 0 repeated", @"card\101EOSR5: 1, 0 repeated"], Folders(detail));
    }

    [Fact]
    public void A_photo_in_several_folders_is_called_out_as_repeated_in_the_folders_below_the_first()
    {
        var one = t.Photo("card/100EOSR5/1.CR3", "2025-08-12 09:00:00", contentSeed: 1);
        var two = t.Photo("card/100EOSR5/2.CR3", "2025-08-12 09:01:00", contentSeed: 2);
        t.Photo("card/100EOSR5/3.CR3", "2025-08-12 09:02:00", contentSeed: 3);
        Directory.CreateDirectory(t.PathOf("backup/Free Trail"));
        File.Copy(one, t.PathOf("backup/Free Trail/trail-1.CR3"));
        File.Copy(two, t.PathOf("backup/Free Trail/trail-2.CR3"));
        File.Copy(two, t.PathOf("backup/Free Trail/trail-2 again.CR3"));   // twice in the same folder: still one Photo there
        t.Photo("backup/Free Trail/4.CR3", "2025-08-12 09:03:00", contentSeed: 4);
        t.Library.Scan(t.PhotosRoot);

        Assert.Equal([@"backup\Free Trail: 3, 0 repeated", @"card\100EOSR5: 3, 2 repeated"], Folders(Detail()));
    }

    [Fact]
    public void A_photo_whose_copies_are_all_gone_is_counted_apart()
    {
        t.Photo("card/1.CR3", "2025-08-12 09:00:00");
        var gone = t.Photo("card/2.CR3", "2025-08-12 09:01:00");
        t.Library.Scan(t.PathOf("card"));
        File.Delete(gone);
        t.Reopen().RecheckSources();

        var detail = Detail();

        Assert.Equal(["card: 1, 0 repeated"], Folders(detail));
        Assert.Equal(1, detail.PhotosWithNoCopy);
    }

    [Fact]
    public void A_folder_on_a_source_that_is_not_connected_says_so()
    {
        t.Drive("card", memoryCard: true);
        var one = t.Photo("card/DCIM/100EOSR5/1.CR3", "2025-08-12 09:00:00", contentSeed: 1);
        t.Photo("card/DCIM/100EOSR5/2.CR3", "2025-08-12 09:01:00", contentSeed: 2);
        Directory.CreateDirectory(t.PathOf("backup"));
        File.Copy(one, t.PathOf("backup/1.CR3"));
        t.Library.Scan(t.PathOf("card"));
        t.Library.Scan(t.PathOf("backup"));

        Directory.Move(t.PathOf("card"), t.PathOf("drawer"));   // the card is taken out of the reader
        t.Reopen().RecheckSources();

        var folders = Detail().Folders;

        Assert.Equal(
            [(t.PathOf(@"card\DCIM\100EOSR5"), t.PathOf("card"), true, true), (t.PathOf("backup"), t.PathOf("backup"), false, false)],
            folders.Select(f => (f.Path, f.Source?.Path, f.Source?.IsMemoryCard ?? false, f.NotConnected)));
    }

    [Fact]
    public void After_finish_the_output_subfolder_is_listed_last_and_the_copied_photos_are_marked()
    {
        // One Sequence, so the pane shows all three.
        t.Photo("card/1.CR3", "2025-08-12 09:00:00.0", contentSeed: 1);
        t.Photo("card/2.CR3", "2025-08-12 09:00:00.2", contentSeed: 2);
        t.Photo("card/3.CR3", "2025-08-12 09:00:00.4", contentSeed: 3);
        t.Library.Scan(t.PathOf("card"));
        t.Library.SetOutputFolder(t.PathOf("out"));
        var review = t.Library.OpenReview(TheSession().Id);
        review.Keep();
        review.Keep();
        t.Library.Finish(t.Library.PlanFinish(TheSession().Id));

        var detail = Detail();

        Assert.Equal(
            [("card", 3, false), (@"out\2025-08-12", 2, true)],
            detail.Folders.Select(f => (Path.GetRelativePath(t.PhotosRoot, f.Path), f.Photos, f.InOutputFolder)));
        Assert.Equal([true, true, false], detail.Stopped.Sequences.SelectMany(s => s.Photos).Select(p => p.IsCopied));
    }
}
