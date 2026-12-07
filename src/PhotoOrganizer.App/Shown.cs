using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PhotoOrganizer.App;

/// <summary>How the screens write sizes and drive names, and build the entries of their key bars.</summary>
static class Shown
{
    /// <summary>Sizes as Explorer shows them: 1 GB is 1024³ bytes.</summary>
    public static string Size(long bytes)
    {
        const double GB = 1024d * 1024 * 1024, MB = 1024d * 1024;
        return bytes >= 10 * GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N0} GB")
            : bytes >= GB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / GB:N1} GB")
            : bytes >= MB ? string.Create(CultureInfo.InvariantCulture, $"{bytes / MB:N0} MB")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(bytes / 1024d):N0} KB");
    }

    /// <summary>"D:" for <c>D:\</c>; a folder declared a drive (in tests) keeps its path.</summary>
    public static string DriveName(string root) =>
        root.Length == 3 && root[1] == ':' ? root[..2] : Path.TrimEndingDirectorySeparator(root);

    /// <summary>
    /// A key bar entry: a key cap for each of <paramref name="keys"/>, then what they do, styled from
    /// <paramref name="screen"/>'s resources. The caller sets its margin and adds it to its key bar.
    /// </summary>
    public static StackPanel KeyEntry(FrameworkElement screen, string action, params string[] keys)
    {
        var entry = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var key in keys)
            entry.Children.Add(new Border
            {
                Style = (Style)screen.FindResource("KeyCap"),
                Child = new TextBlock { Text = key, Style = (Style)screen.FindResource("KeyCapText") },
            });
        entry.Children.Add(new TextBlock
        {
            Text = action,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)screen.FindResource("TextSecondary"),
        });
        return entry;
    }
}
