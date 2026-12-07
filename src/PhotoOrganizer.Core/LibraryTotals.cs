namespace PhotoOrganizer.Core;

/// <summary>
/// The counts in the header of the Session list. <see cref="Files"/> is every Copy known, including those on a Source
/// that is not connected. <see cref="DuplicatesHidden"/> is the files found minus the distinct Photos they hold;
/// a Photo whose Copies are all gone is still shown and counted in <see cref="Photos"/>, but holds no file.
/// </summary>
public sealed record LibraryTotals(int Photos, int Sessions, int Files, int DuplicatesHidden);
