using System.Runtime.InteropServices;
using System.Windows;
using CppSpy.App.Services;
using CppSpy.Core;

namespace CppSpy.App.Dialogs;

public partial class CrashDialog : Window
{
    private readonly string _details;

    private CrashDialog(string details)
    {
        InitializeComponent();
        _details = details;
        Summary.Text = "CPPSpy hit an unexpected error and is still running. Unsaved work may be affected. Copy the details for a bug report.";
        LogPath.Text = $"Logged to {PathDisplay.Mask(CrashLog.FilePath)}";
        Details.Text = details;
    }

    public static void ShowFor(Window? owner, string details)
    {
        var dialog = new CrashDialog(details);
        if (owner is { IsVisible: true }) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowDialog();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_details);
            CopyButton.Content = "Copied";
        }
        catch (ExternalException)
        {
            CopyButton.Content = "Copy failed";
        }
    }
}
