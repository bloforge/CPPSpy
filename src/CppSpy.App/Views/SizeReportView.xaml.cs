using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public partial class SizeReportView : UserControl
{
    private readonly SizeReport? _report;
    private IReadOnlyList<SizeLine> _shown = [];

    public SizeReportView(SizeReport report)
    {
        InitializeComponent();
        _report = report;
        long wasted = report.Duplicates.Sum(line => line.Wasted);
        int groups = report.Duplicates.Select(line => line.Name).Distinct().Count();
        Summary.Text = $"{report.Objects:N0} object(s), {report.TotalBytes:N0} bytes. " +
                       $"{groups:N0} group(s) of identical content waste {wasted:N0} bytes.";
        ShowSection();
    }

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e) => ShowSection();

    private void ShowSection()
    {
        if (_report is null) return;
        _shown = Section.SelectedIndex switch
        {
            1 => _report.ByFile,
            2 => _report.Largest,
            3 => _report.Duplicates,
            _ => _report.ByType,
        };
        Grid.ItemsSource = _shown;
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export size report", Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*", FileName = "asset-sizes.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(false));
            writer.WriteLine("name,objects,bytes,wasted_bytes,file,path_id,type");
            foreach (var line in _shown)
                writer.WriteLine(string.Join(',', Csv(line.Name), line.Count, line.Bytes, line.Wasted, Csv(line.File), line.PathId, Csv(line.TypeName)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
}
