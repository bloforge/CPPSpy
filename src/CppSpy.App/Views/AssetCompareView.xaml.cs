using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public partial class AssetCompareView : UserControl
{
    private IReadOnlyList<AssetDiffLine> _lines = [];
    private IReadOnlyList<AssetDiffLine> _shown = [];

    public AssetCompareView(IReadOnlyList<AssetDiffLine> lines, string oldName, string newName)
    {
        InitializeComponent();
        _lines = lines;
        Summary.Text = $"{oldName} to {newName}: " +
                       $"{Count(AssetDiffStatus.Changed):N0} changed, {Count(AssetDiffStatus.Added):N0} added, " +
                       $"{Count(AssetDiffStatus.Removed):N0} removed, {Count(AssetDiffStatus.Same):N0} unchanged.";
        Filter.SelectionChanged += (_, _) => ShowFilter();
        ShowFilter();
    }

    private int Count(AssetDiffStatus status) => _lines.Count(line => line.Status == status);

    private void ShowFilter()
    {
        _shown = Filter.SelectedIndex switch
        {
            1 => Having(AssetDiffStatus.Changed),
            2 => Having(AssetDiffStatus.Added),
            3 => Having(AssetDiffStatus.Removed),
            4 => Having(AssetDiffStatus.Same),
            _ => _lines.Where(line => line.Status != AssetDiffStatus.Same).ToList(),
        };
        Grid.ItemsSource = _shown;
    }

    private List<AssetDiffLine> Having(AssetDiffStatus status) => _lines.Where(line => line.Status == status).ToList();

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export asset changes", Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*", FileName = "asset-changes.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(false));
            writer.WriteLine("status,type,name,old_file,old_path_id,old_bytes,new_file,new_path_id,new_bytes");
            foreach (var line in _shown)
                writer.WriteLine(string.Join(',', line.Status, Csv(line.TypeName), Csv(line.Name), Csv(line.LeftFile), line.LeftPathId, line.LeftSize,
                    Csv(line.RightFile), line.RightPathId, line.RightSize));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
}
