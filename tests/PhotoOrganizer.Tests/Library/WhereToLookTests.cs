using PhotoOrganizer.Core;
using PhotoOrganizer.Tests.Support;

namespace PhotoOrganizer.Tests.Library;

/// <summary>
/// "Where to look" on the first-run screen: one entry per drive, each with the folders chosen or marked in it, as
/// <see cref="PhotoLibrary.WhereToLook"/> groups them. Reads the library and the drive list only.
/// </summary>
public class WhereToLookTests : IDisposable
{
    readonly TempLibrary t = new();

    public void Dispose() => t.Dispose();

    [Fact]
    public void Each_drive_lists_the_sources_and_developed_folders_inside_it_in_order_of_path()
    {
        var disk = t.Drive("disk");
        var card = t.Drive("card", memoryCard: true);
        t.Library.AddSource(t.PathOf("disk/Photos"));
        t.Library.AddSource(t.PathOf("disk/Archive"));
        t.Library.SetDevelopedFolder(t.PathOf("disk/Photos"), true);
        t.Library.SetDevelopedFolder(t.PathOf("disk/Edited"), true);
        t.Library.AddSource(card);

        var places = t.Library.WhereToLook(alsoShown: []);

        Assert.Equal([disk, card], places.Select(d => d.Root).ToArray());
        Assert.False(places[0].IsSource);
        Assert.True(places[1].IsSource);
        Assert.Equal(DriveKind.MemoryCard, places[1].Drive?.Kind);
        Assert.Equal(
            [(t.PathOf("disk/Archive"), true, false), (t.PathOf("disk/Edited"), false, true), (t.PathOf("disk/Photos"), true, true)],
            places[0].Folders.Select(f => (f.Path, f.IsSource, f.IsDeveloped)).ToArray());
        Assert.Empty(places[1].Folders);
    }

    [Fact]
    public void A_source_on_a_drive_that_is_not_connected_is_listed_under_that_drive()
    {
        var card = t.Drive("card", memoryCard: true);
        t.Library.AddSource(t.PathOf("card/DCIM"));
        t.Drives.Undeclare(card);   // the card is taken out of the reader

        var drive = Assert.Single(t.Library.WhereToLook(alsoShown: []), d => d.Folders.Count > 0);

        Assert.Null(drive.Drive);
        Assert.True(drive.WasMemoryCard);
        Assert.Equal([t.PathOf("card/DCIM")], drive.Folders.Select(f => f.Path).ToArray());
    }

    [Fact]
    public void A_folder_unticked_on_this_visit_stays_listed_but_not_as_a_source()
    {
        t.Drive("disk");
        t.Library.AddSource(t.PathOf("disk/Photos"));
        t.Library.RemoveSource(t.PathOf("disk/Photos"));

        var places = t.Library.WhereToLook(alsoShown: [t.PathOf("disk/Photos")]);

        var folder = Assert.Single(Assert.Single(places).Folders);
        Assert.Equal((t.PathOf("disk/Photos"), false, false), (folder.Path, folder.IsSource, folder.IsDeveloped));
    }
}
