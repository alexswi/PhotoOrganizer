using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using PhotoOrganizer.Core;
using PhotoOrganizer.Core.Review;
using PhotoOrganizer.Core.Sessions;

namespace PhotoOrganizer.App.Sessions;

/// <summary>
/// One row of the Session list as drawn: dates, name, counts with a bar of Kept / Rejected / Undecided, how far along
/// the Session is, and a few thumbnails. While the photographer renames it (F2), it holds the name being typed.
/// </summary>
sealed class SessionRow : INotifyPropertyChanged
{
    static readonly CultureInfo Numbers = CultureInfo.GetCultureInfo("en-US");

    public SessionRow(SessionSummary session, SessionState state, IReadOnlyList<ReviewPhoto> thumbnails)
    {
        Session = session;
        State = state;
        Thumbnails = thumbnails.Select(p => new ThumbnailSlot(p)).ToList();
    }

    public SessionSummary Session { get; }

    /// <summary>The start date, e.g. "2025-08-12".</summary>
    public string DateText => Session.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>"one day", "two days, to 06-15", or with the year when the Session ends in another one.</summary>
    public string SpanText => SpanOf(Session.Date, Session.LastDate);

    public bool IsNamed => Session.Name != null;

    public string NameText => Session.Name ?? "Not named yet";

    /// <summary>"1,739 photos · 212 kept · 391 rejected · 1,136 undecided", or "2,214 photos · none judged".</summary>
    public string CountsText
    {
        get
        {
            var c = Session.Counts;
            var photos = Session.PhotoCount == 1 ? "1 photo" : string.Format(Numbers, "{0:N0} photos", Session.PhotoCount);
            return c.Kept + c.Rejected == 0
                ? $"{photos} · none judged"
                : string.Format(Numbers, "{0} · {1:N0} kept · {2:N0} rejected · {3:N0} undecided", photos, c.Kept, c.Rejected, c.Undecided);
        }
    }

    // The bar: each part as wide as its share of the Photos.
    public GridLength KeptWidth => new(Session.Counts.Kept, GridUnitType.Star);
    public GridLength RejectedWidth => new(Session.Counts.Rejected, GridUnitType.Star);
    public GridLength UndecidedWidth => new(Session.Counts.Undecided, GridUnitType.Star);

    /// <summary>How far along the Session is (<see cref="PhotoLibrary.SessionStates"/>); the row's colour for it is set in the list's template.</summary>
    public SessionState State { get; }

    /// <summary>"Not started", "In review", "Finished · clean-up waiting" or "Finished and cleaned up".</summary>
    public string StateText => State switch
    {
        SessionState.NotStarted => "Not started",
        SessionState.InReview => "In review",
        SessionState.CleanUpWaiting => "Finished · clean-up waiting",
        SessionState.CleanedUp => "Finished and cleaned up",
        _ => "",
    };

    public IReadOnlyList<ThumbnailSlot> Thumbnails { get; }

    bool isRenaming;
    string renameText = "";
    string? renameProblem;

    /// <summary>True while F2's name box is open on this row.</summary>
    public bool IsRenaming
    {
        get => isRenaming;
        private set => Set(ref isRenaming, value);
    }

    /// <summary>The name being typed. Checked as it changes, so the row says at once why a name cannot be used.</summary>
    public string RenameText
    {
        get => renameText;
        set
        {
            if (!Set(ref renameText, value)) return;
            RenameProblem = SessionName.Clean(value).Length == 0 ? null : SessionName.Problem(value);
        }
    }

    /// <summary>Why the name typed cannot be used, or null.</summary>
    public string? RenameProblem
    {
        get => renameProblem;
        set => Set(ref renameProblem, value);
    }

    public void StartRename()
    {
        RenameText = Session.Name ?? "";
        RenameProblem = null;
        IsRenaming = true;
    }

    public void StopRename()
    {
        IsRenaming = false;
        RenameProblem = null;
    }

    /// <summary>True when the name typed is the one the Session already has (or nothing, for an unnamed one): Enter just closes the box.</summary>
    public bool RenameChangesNothing => SessionName.Clean(RenameText) == (Session.Name ?? "");

    static readonly string[] Words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    static string SpanOf(DateOnly first, DateOnly last)
    {
        int days = last.DayNumber - first.DayNumber + 1;
        if (days <= 1) return "one day";
        var count = days < Words.Length ? Words[days] : days.ToString(CultureInfo.InvariantCulture);
        var to = last.ToString(last.Year == first.Year ? "MM-dd" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{count} days, to {to}";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>One thumbnail of a row: empty until it is decoded off the screen thread.</summary>
sealed class ThumbnailSlot(ReviewPhoto photo) : INotifyPropertyChanged
{
    public ReviewPhoto Photo { get; } = photo;

    ImageSource? image;

    public ImageSource? Image
    {
        get => image;
        set
        {
            if (ReferenceEquals(image, value)) return;
            image = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
