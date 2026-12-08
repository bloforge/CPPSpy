using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public sealed record AssetStringRow(string File, string ObjectName, string TypeName, string Script, string Field, string SecretCategory, string Display, string FullText);

public partial class StringsInAssetsView : UserControl
{
    private const int DisplayLength = 300;

    private readonly List<AssetStringRow> _rows;
    private readonly Action<string>? _showInCode;
    private List<AssetStringRow> _shown = [];

    public StringsInAssetsView(IReadOnlyList<AssetText> texts, bool limitReached, Action<string>? showInCode)
    {
        InitializeComponent();
        _showInCode = showInCode;
        _rows = texts.Select(Row).ToList();
        CountText.Text = limitReached
            ? $"{_rows.Count:N0} string(s) shown, the limit was reached so the list is incomplete"
            : $"{_rows.Count:N0} string(s) from the loaded files, {_rows.Count(row => row.SecretCategory.Length > 0):N0} look like secrets";
        Apply();
    }

    private static AssetStringRow Row(AssetText text) => new(
        text.File, text.ObjectName, text.TypeName, text.Script, text.Field, text.SecretCategory ?? "",
        Preview(text.Text), text.Text);

    private static string Preview(string text)
    {
        string flat = text.ReplaceLineEndings(" ");
        return flat.Length <= DisplayLength ? flat : flat[..DisplayLength] + "...";
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => Apply();

    private void Apply()
    {
        string needle = Filter.Text.Trim();
        bool secretsOnly = SecretsOnly.IsChecked == true;
        var shown = _rows.Where(row =>
                (!secretsOnly || row.SecretCategory.Length > 0)
                && (needle.Length == 0 || row.FullText.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || row.File.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || row.ObjectName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || row.Field.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Grid.ItemsSource = shown;
        _shown = shown;
    }

    private void OnShowInCode(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is AssetStringRow row) _showInCode?.Invoke(row.FullText);
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export strings", Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*", FileName = "assets-strings.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(false));
            writer.WriteLine("file,object,type,script,field,secret,text");
            foreach (var row in _shown)
                writer.WriteLine(string.Join(',', Csv(row.File), Csv(row.ObjectName), Csv(row.TypeName), Csv(row.Script), Csv(row.Field), Csv(row.SecretCategory), Csv(row.FullText)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string Csv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
}
