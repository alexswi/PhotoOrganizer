using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Grouping;

namespace PhotoOrganizer.Tests.Grouping;

/// <summary>Splitting a Session at the current Photo of the review: that Photo and every later one become a new Session.</summary>
public class SessionSplitTests
{
    static readonly Camera R5 = new("Canon EOS R5", "111111111111");

    sealed record Shot(string Time);

    static DateTime Time(Shot s) => DateTime.Parse("2025-08-12 " + s.Time, System.Globalization.CultureInfo.InvariantCulture);

    static readonly Shot[] Day = [new("09:00:00.00"), new("11:30:00.00"), new("16:00:00.00"), new("16:05:00.00")];

    [Fact]
    public void On_the_first_photo_there_is_nothing_to_split()
    {
        Assert.Null(SessionSplit.At(Day, 0));
    }

    [Fact]
    public void In_the_middle_the_current_photo_and_every_later_one_move_to_the_new_session()
    {
        var cut = SessionSplit.At(Day, 2);

        Assert.NotNull(cut);
        Assert.Equal(["09:00:00.00", "11:30:00.00"], cut.Stay.Select(s => s.Time));
        Assert.Equal(["16:00:00.00", "16:05:00.00"], cut.Move.Select(s => s.Time));
    }

    [Fact]
    public void On_the_last_photo_it_moves_alone()
    {
        var cut = SessionSplit.At(Day, 3);

        Assert.NotNull(cut);
        Assert.Equal(["09:00:00.00", "11:30:00.00", "16:00:00.00"], cut.Stay.Select(s => s.Time));
        Assert.Equal(["16:05:00.00"], cut.Move.Select(s => s.Time));
    }

    [Fact]
    public void A_position_outside_the_session_splits_nothing()
    {
        Assert.Null(SessionSplit.At(Day, -1));
        Assert.Null(SessionSplit.At(Day, Day.Length));
    }

    [Fact]
    public void A_split_inside_a_sequence_leaves_one_sequence_on_each_side()
    {
        Shot[] burst = [new("10:00:00.00"), new("10:00:00.10"), new("10:00:00.20"), new("10:00:00.30"), new("10:00:00.40")];
        Assert.Single(Sequences.Split(burst, Time, _ => R5));

        var cut = SessionSplit.At(burst, 2);

        Assert.NotNull(cut);
        Assert.Equal([new Sequence(0, 2)], Sequences.Split(cut.Stay, Time, _ => R5));
        Assert.Equal([new Sequence(0, 3)], Sequences.Split(cut.Move, Time, _ => R5));
    }
}
