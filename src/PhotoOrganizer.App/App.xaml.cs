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
            library = PhotoLibrary.Open(options.DataDirectory, recycleBin: new WindowsRecycleBin());
            if (options.OutputFolder != null && library.OutputFolder == null) library.SetOutputFolder(LongPaths.Expand(options.OutputFolder));
            if (options.FolderToScan != null) library.AddSource(LongPaths.Expand(options.FolderToScan));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "PhotoOrganizer could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MainWindow = new MainWindow(library);
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        library?.Dispose();
        base.OnExit(e);
    }
}
