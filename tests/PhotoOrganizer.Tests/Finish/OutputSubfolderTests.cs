using PhotoOrganizer.Core.Finish;

namespace PhotoOrganizer.Tests.Finish;

/// <summary>The name of the Output folder's subfolder a Session becomes.</summary>
public class OutputSubfolderTests
{
    static readonly DateOnly Day = new(2025, 8, 12);

    [Fact]
    public void Start_date_then_name() => Assert.Equal("2025-08-12 Free Trail", OutputSubfolder.NameOf(Day, "Free Trail"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_session_with_no_name_yet_gets_the_date_alone(string? name) => Assert.Equal("2025-08-12", OutputSubfolder.NameOf(Day, name));

    [Fact]
    public void Characters_windows_does_not_allow_in_a_folder_name_become_underscores() =>
        Assert.Equal("2025-08-12 Bern_Thun_ 1_2", OutputSubfolder.NameOf(Day, "Bern/Thun? 1:2"));

    [Fact]
    public void Trailing_dots_and_spaces_are_left_out() =>
        Assert.Equal("2025-08-12 Alps", OutputSubfolder.NameOf(Day, "Alps... "));
}
