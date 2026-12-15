using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Analysis;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public partial class ComplexityReportView : UserControl
{
    private readonly IReadOnlyList<ComplexityRow> _rows;

    public ComplexityReportView(IReadOnlyList<ComplexityRow> rows)
    {
        InitializeComponent();
        _rows = rows;
        int managed = rows.Count(row => row.Managed);
        Summary.Text = $"{rows.Count:N0} function(s), {managed:N0} managed. Click a header to sort, double-click a row to go there.";
        Grid.ItemsSource = rows.OrderByDescending(row => row.Complexity).ThenBy(row => row.Addr).ToList();
    }

    public event Action<ulong>? Navigate;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is ComplexityRow row) Navigate?.Invoke(row.Addr);
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export complexity report", Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*", FileName = "complexity.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new System.Text.UTF8Encoding(false));
            writer.Write(ComplexityReport.Csv(_rows));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
