using PhotoOrganizer.Core.Cr3;
using PhotoOrganizer.Core.Grouping;

namespace PhotoOrganizer.Tests.Grouping;

public class SequenceSplittingTests
{
    static readonly Camera R5 = new("Canon EOS R5", "111111111111");
    static readonly Camera OtherR5 = new("Canon EOS R5", "222222222222");
    static readonly Camera R6 = new("Canon EOS R6", null);

    sealed record Shot(string Time, Camera Camera);

    static Shot At(string time, Camera? camera = null) => new(time, camera ?? R5);

    static DateTime Time(Shot s) => DateTime.Parse("2025-08-12 " + s.Time, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Sequences as runs of their Photos' times, for readable assertions.</summary>
    static string[][] Split(params Shot[] shots) =>
        Sequences.Split(shots, Time, s => s.Camera).Select(q => shots[q.Start..(q.Start + q.Count)].Select(s => s.Time).ToArray()).ToArray();

    [Fact]
    public void Photos_half_a_second_apart_are_one_sequence()
    {
        var sequences = Split(At("09:02:49.00"), At("09:02:49.50"), At("09:02:50.00"));

        Assert.Equal([["09:02:49.00", "09:02:49.50", "09:02:50.00"]], sequences);
    }

    [Fact]
    public void A_gap_of_more_than_half_a_second_starts_a_new_sequence()
    {
        var sequences = Split(At("09:02:49.00"), At("09:02:49.5001"), At("09:02:49.60"));

        Assert.Equal([["09:02:49.00"], ["09:02:49.5001", "09:02:49.60"]], sequences);
    }

    [Fact]
    public void A_change_of_camera_starts_a_new_sequence_even_without_a_gap()
    {
        var sequences = Split(At("10:00:00.00", R5), At("10:00:00.05", R6), At("10:00:00.10", R6), At("10:00:00.15", R5));

        Assert.Equal([["10:00:00.00"], ["10:00:00.05", "10:00:00.10"], ["10:00:00.15"]], sequences);
    }

    [Fact]
    public void Two_bodies_of_the_same_model_are_different_cameras()
    {
        var sequences = Split(At("10:00:00.00", R5), At("10:00:00.05", OtherR5));

        Assert.Equal([["10:00:00.00"], ["10:00:00.05"]], sequences);
    }

    [Fact]
    public void A_single_photo_is_a_sequence_of_one_and_no_photos_make_no_sequences()
    {
        Assert.Equal([["08:00:00"]], Split(At("08:00:00")));
        Assert.Empty(Split());
    }

    [Fact]
    public void Sequences_cover_every_photo_in_order_without_overlap()
    {
        var sequences = Sequences.Split(
            new[] { At("08:00:00"), At("08:00:00.1"), At("08:00:05"), At("08:00:09"), At("08:00:09.3") }, Time, s => s.Camera);

        Assert.Equal(new[] { new Sequence(0, 2), new Sequence(2, 1), new Sequence(3, 2) }, sequences);
    }
}
