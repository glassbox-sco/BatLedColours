using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using BatLedColours.Core;

namespace BatLedColours;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnUnhandled;
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var file = Path.Combine(AppSettings.Dir, "crash.log");
        try
        {
            Directory.CreateDirectory(AppSettings.Dir);
            File.AppendAllText(file, $"{DateTime.Now:u}{Environment.NewLine}{e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* nothing more we can do */ }

        MessageBox.Show(
            "Something went wrong:\n\n" + e.Exception.Message + "\n\nDetails were saved to:\n" + file,
            "BatLedColours", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;

        // If the main window never appeared there is nothing left to use: don't leave an invisible process behind.
        if (MainWindow == null || !MainWindow.IsVisible) Shutdown(1);
    }
}
