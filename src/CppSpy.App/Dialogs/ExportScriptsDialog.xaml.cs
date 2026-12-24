using System.Windows;
using System.Windows.Controls;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Dialogs;

public partial class ExportScriptsDialog : Window
{
    private readonly bool _unityAssets;

    private ExportScriptsDialog(int count, string? initialFolder, bool unityAssets = false)
    {
        InitializeComponent();
        _unityAssets = unityAssets;
        Title = unityAssets ? "Export Unity Scripts" : "Export";
        Prompt.Text = unityAssets
            ? $"Exporting {count:N0} script{(count == 1 ? "" : "s")} into a Unity Assets folder."
            : $"Exporting {count:N0} type{(count == 1 ? "" : "s")}.";
        if (unityAssets)
        {
            FormatPanel.Visibility = Visibility.Collapsed;
            OffsetsBox.Visibility = Visibility.Collapsed;
        }
        Describe();
        FolderBox.Text = PathDisplay.Mask(initialFolder ?? "");
        Loaded += (_, _) => { FolderBox.Focus(); FolderBox.SelectAll(); };
    }

    public string Folder => PathDisplay.Expand(FolderBox.Text.Trim());
    public bool IncludeBodies => BodiesBox.IsChecked == true;

    private bool CSharp => LanguageBox.SelectedIndex != 1;

    private bool Cpp => LanguageBox.SelectedIndex != 0;

    public static (string Folder, ScriptExportOptions Options)? Ask(Window owner, int count, string? initialFolder = null)
    {
        var dialog = new ExportScriptsDialog(count, initialFolder) { Owner = owner };
        return dialog.ShowDialog() == true
            ? (dialog.Folder, new ScriptExportOptions(dialog.CSharp, dialog.Cpp, dialog.IncludeBodies, dialog.OffsetsBox.IsChecked == true))
            : null;
    }

    public static (string Folder, bool IncludeBodies)? AskUnityAssets(Window owner, int count, string? initialFolder = null)
    {
        var dialog = new ExportScriptsDialog(count, initialFolder, unityAssets: true) { Owner = owner };
        return dialog.ShowDialog() == true ? (dialog.Folder, dialog.IncludeBodies) : null;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Description is not null) Describe();
    }

    private void Describe()
    {
        Description.Text = _unityAssets ? "Writes C# files, an assembly definition, and a syntax report into Assets/CppSpy/Generated."
            : CSharp && Cpp ? "Writes one .cs file into a c# folder and one .cpp file into a cpp folder per type."
            : CSharp ? "Writes one .cs file per type into a c# folder."
            : "Writes one .cpp file per type into a cpp folder.";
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
