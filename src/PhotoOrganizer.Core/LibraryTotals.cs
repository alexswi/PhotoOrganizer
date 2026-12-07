namespace PhotoOrganizer.Core;

/// <summary>
/// The counts in the header of the Session list. <see cref="Copies"/> is every Copy known, including those on a Source
/// that is not connected. <see cref="DuplicatesHidden"/> is the Copies of the Photos shown (so not of the Developed
/// ones) minus those Photos, leaving out the Copies in the Output folder; a Photo whose Copies are all gone is still
/// shown and counted in <see cref="Photos"/>, but holds no Copy.
/// </summary>
public sealed record LibraryTotals(int Photos, int Sessions, int Copies, int DuplicatesHidden);
