using System.Windows;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

public partial class App : Application
{
    PhotoLibrary? library;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartupOptions options;
        try
        {
            options = StartupOptions.Parse(e.Args, Environment.GetEnvironmentVariable);
            library = PhotoLibrary.Open(options.DataDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "PhotoOrganizer could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MainWindow = new MainWindow(library, options.FolderToScan);
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        library?.Dispose();
        base.OnExit(e);
    }
}
