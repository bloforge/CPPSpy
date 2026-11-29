using System.Windows;
using CppSpy.Core;
using Microsoft.Win32;

namespace CppSpy.App.Dialogs;

public partial class ExportScriptsDialog : Window
{
    private ExportScriptsDialog(int count, string? initialFolder)
    {
        InitializeComponent();
        Prompt.Text = $"Exporting {count:N0} script{(count == 1 ? "" : "s")} as C# and C++.";
        FolderBox.Text = PathDisplay.Mask(initialFolder ?? "");
        Loaded += (_, _) => { FolderBox.Focus(); FolderBox.SelectAll(); };
    }

    public string Folder => PathDisplay.Expand(FolderBox.Text.Trim());
    public bool IncludeBodies => BodiesBox.IsChecked == true;

    public static (string Folder, bool IncludeBodies)? Ask(Window owner, int count, string? initialFolder = null)
    {
        var dialog = new ExportScriptsDialog(count, initialFolder) { Owner = owner };
        return dialog.ShowDialog() == true ? (dialog.Folder, dialog.IncludeBodies) : null;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a destination folder" };
        if (FolderBox.Text.Length > 0) dialog.InitialDirectory = PathDisplay.Expand(FolderBox.Text);
        if (dialog.ShowDialog(this) == true) FolderBox.Text = PathDisplay.Mask(dialog.FolderName);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Folder.Length == 0)
        {
            Hint.Text = "destination folder is empty";
            Hint.Foreground = System.Windows.Media.Brushes.IndianRed;
            Hint.Visibility = Visibility.Visible;
            return;
        }
        DialogResult = true;
    }
}
