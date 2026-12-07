using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>Keeping and rejecting Photos through the library, and what is remembered of it between runs.</summary>
public class DecisionsTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    ReviewState OpenTheSession() => t.Library.OpenReview(t.Library.ListSessions().Single().Id);

    static Dictionary<string, Decision> DecisionsByFile(ReviewState review) =>
        review.Photos.Select((p, i) => (p, i)).ToDictionary(x => x.p.FileName ?? $"photo {x.p.Id}", x => review.DecisionOf(x.i));

    [Fact]
    public void Decisions_are_there_after_the_app_is_closed_and_opened_again()
    {
        t.Photo("a.CR3", "2025-08-12 09:00:00");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Photo("c.CR3", "2025-08-12 09:10:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.Keep();
        review.Reject();

        t.Reopen();

        Assert.Equal(new Dictionary<string, Decision> { ["a.CR3"] = Decision.Kept, ["b.CR3"] = Decision.Rejected, ["c.CR3"] = Decision.Undecided },
            DecisionsByFile(OpenTheSession()));
    }

    [Fact]
    public void A_settled_sequence_is_there_after_the_app_is_closed_and_opened_again()
    {
        t.Photo("a1.CR3", "2025-08-12 09:00:00.0");
        t.Photo("a2.CR3", "2025-08-12 09:00:00.2");
        t.Photo("a3.CR3", "2025-08-12 09:00:00.4");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.NextPhoto();
        review.KeepThisRejectRest();

        t.Reopen();

        var reopened = OpenTheSession();
        Assert.Equal(new Dictionary<string, Decision>
        {
            ["a1.CR3"] = Decision.Rejected, ["a2.CR3"] = Decision.Kept, ["a3.CR3"] = Decision.Rejected, ["b.CR3"] = Decision.Undecided,
        }, DecisionsByFile(reopened));
        Assert.Equal("b.CR3", reopened.CurrentPhoto.FileName);
    }

    [Fact]
    public void An_undone_decision_is_undone_in_the_library_too()
    {
        t.Photo("a1.CR3", "2025-08-12 09:00:00.0");
        t.Photo("a2.CR3", "2025-08-12 09:00:00.2");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.Reject();
        review.KeepThisRejectRest();   // on a2: a1 Rejected stays, a2 Kept
        review.Keep();                 // on b
        review.Undo();
        review.Undo();

        t.Reopen();

        var reopened = OpenTheSession();
        Assert.Equal(new Dictionary<string, Decision> { ["a1.CR3"] = Decision.Rejected, ["a2.CR3"] = Decision.Undecided, ["b.CR3"] = Decision.Undecided },
            DecisionsByFile(reopened));
        Assert.Equal("a2.CR3", reopened.CurrentPhoto.FileName);
    }

    [Fact]
    public void A_rejected_photo_found_again_on_a_memory_card_stays_rejected()
    {
        var original = t.Photo("pc/a.CR3", "2025-08-12 09:00:00");
        t.Photo("pc/b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        OpenTheSession().Reject();
        var card = t.Drive("card", memoryCard: true);
        Directory.CreateDirectory(Path.Combine(card, "DCIM"));
        File.Copy(original, Path.Combine(card, "DCIM", "a-again.CR3"));
        t.Library.AddSource(card);

        t.Reopen().RecheckSources();

        var review = OpenTheSession();
        Assert.Equal(2, review.Photos.Count);
        Assert.Equal(2, review.Photos[0].Copies.Count);
        Assert.Equal(Decision.Rejected, review.DecisionOf(0));
    }

    [Fact]
    public void A_decision_holds_for_every_copy_of_the_photo()
    {
        var first = t.Photo("pc/a.CR3", "2025-08-12 09:00:00");
        var backup = t.PathOf("backup/renamed.CR3");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(first, backup);
        t.Library.Scan(t.PhotosRoot);

        OpenTheSession().Keep();
        t.Reopen();

        var review = OpenTheSession();
        var photo = Assert.Single(review.Photos);
        Assert.Equal(2, photo.Copies.Count);
        Assert.Equal(Decision.Kept, review.DecisionOf(0));
    }

    [Fact]
    public void A_decision_is_remembered_when_every_copy_is_gone_and_applies_again_when_one_comes_back()
    {
        var file = t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PathOf("card"));
        OpenTheSession().Reject();
        var aside = t.PathOf("aside.bin");
        File.Move(file, aside);

        t.Reopen().RecheckSources();
        var whileGone = OpenTheSession();
        Assert.Empty(whileGone.Photos[0].Copies);
        Assert.Equal(Decision.Rejected, whileGone.DecisionOf(0));

        File.Move(aside, file);
        t.Reopen().RecheckSources();
        var back = OpenTheSession();
        Assert.Equal("a.CR3", back.Photos[0].FileName);
        Assert.Equal(Decision.Rejected, back.DecisionOf(0));
    }

    [Fact]
    public void A_decision_changes_no_file_on_disk()
    {
        t.Photo("card/a.CR3", "2025-08-12 09:00:00");
        t.Photo("card/b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        var before = FilesUnder(t.PhotosRoot);

        var review = OpenTheSession();
        review.Keep();
        review.Reject();
        review.PreviousPhoto();
        review.Keep();

        Assert.Equal(before, FilesUnder(t.PhotosRoot));
    }

    [Fact]
    public void A_session_never_opened_starts_at_its_first_photo()
    {
        t.Photo("a.CR3", "2025-08-12 09:00:00");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);

        Assert.Equal("a.CR3", OpenTheSession().CurrentPhoto.FileName);
    }

    [Fact]
    public void The_review_opens_on_the_photo_where_the_photographer_left_the_session()
    {
        t.Photo("b.CR3", "2025-08-12 09:00:00");
        t.Photo("c.CR3", "2025-08-12 09:05:00");
        t.Photo("d.CR3", "2025-08-12 09:10:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.NextPhoto();
        review.NextPhoto();
        review.PreviousPhoto();
        // A Photo taken earlier that day turns up, so every position after it moves by one.
        t.Photo("a.CR3", "2025-08-12 08:00:00");
        t.Library.Scan(t.PhotosRoot);

        t.Reopen();

        Assert.Equal("c.CR3", OpenTheSession().CurrentPhoto.FileName);
    }

    [Fact]
    public void The_photo_after_a_decision_is_where_the_review_opens_next_time()
    {
        t.Photo("a.CR3", "2025-08-12 09:00:00");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        OpenTheSession().Keep();

        t.Reopen();

        Assert.Equal("b.CR3", OpenTheSession().CurrentPhoto.FileName);
    }

    [Fact]
    public void Each_session_remembers_its_own_position()
    {
        t.Photo("a.CR3", "2025-08-12 09:00:00");
        t.Photo("b.CR3", "2025-08-12 09:05:00");
        t.Photo("x.CR3", "2025-08-13 09:00:00");
        t.Photo("y.CR3", "2025-08-13 09:05:00");
        t.Library.Scan(t.PhotosRoot);
        var sessions = t.Library.ListSessions();
        t.Library.OpenReview(sessions.Single(s => s.Date.Day == 12).Id).NextPhoto();

        t.Reopen();

        Assert.Equal("b.CR3", t.Library.OpenReview(sessions.Single(s => s.Date.Day == 12).Id).CurrentPhoto.FileName);
        Assert.Equal("x.CR3", t.Library.OpenReview(sessions.Single(s => s.Date.Day == 13).Id).CurrentPhoto.FileName);
    }

    [Fact]
    public void A_split_leaves_every_decision_as_it_was()
    {
        t.Photo("m1.CR3", "2025-08-12 09:00:00");
        t.Photo("m2.CR3", "2025-08-12 09:05:00");
        t.Photo("e1.CR3", "2025-08-12 19:00:00");
        t.Photo("e2.CR3", "2025-08-12 19:05:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.Keep();
        review.Reject();
        review.Reject();

        var evening = t.Library.SplitSession(review.Session.Id, review.Photos[2].Id)!;
        t.Reopen();

        Assert.Equal(new Dictionary<string, Decision> { ["m1.CR3"] = Decision.Kept, ["m2.CR3"] = Decision.Rejected },
            DecisionsByFile(t.Library.OpenReview(review.Session.Id)));
        Assert.Equal(new Dictionary<string, Decision> { ["e1.CR3"] = Decision.Rejected, ["e2.CR3"] = Decision.Undecided },
            DecisionsByFile(t.Library.OpenReview(evening.Id)));
    }

    [Fact]
    public void After_a_split_the_remembered_photo_opens_in_its_new_session_and_the_original_opens_on_its_last_photo()
    {
        t.Photo("m1.CR3", "2025-08-12 09:00:00");
        t.Photo("m2.CR3", "2025-08-12 09:05:00");
        t.Photo("e1.CR3", "2025-08-12 19:00:00");
        t.Photo("e2.CR3", "2025-08-12 19:05:00");
        t.Library.Scan(t.PhotosRoot);
        var review = OpenTheSession();
        review.GoTo(3);

        var evening = t.Library.SplitSession(review.Session.Id, review.Photos[2].Id)!;
        t.Reopen();

        Assert.Equal("m2.CR3", t.Library.OpenReview(review.Session.Id).CurrentPhoto.FileName);
        Assert.Equal("e2.CR3", t.Library.OpenReview(evening.Id).CurrentPhoto.FileName);
    }

    [Fact]
    public void The_counts_of_the_review_leave_developed_photos_out()
    {
        t.Photo("disk/Processed/a.CR3", "2025-08-12 09:00:00");
        t.Photo("disk/Card/b.CR3", "2025-08-12 09:05:00");
        t.Photo("disk/Card/c.CR3", "2025-08-12 09:10:00");
        t.Library.SetDevelopedFolder(t.PathOf("disk/Processed"), true);
        t.Library.Scan(t.PathOf("disk"));

        var review = OpenTheSession();
        review.Keep();

        Assert.Equal(new DecisionCounts(Kept: 1, Rejected: 0, Undecided: 1), review.Counts);
    }

    static List<string> FilesUnder(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc:O}|{f.Attributes}")
            .Order(StringComparer.Ordinal)
            .ToList();
}
