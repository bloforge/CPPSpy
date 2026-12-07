using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public sealed record AntiCheatRow(string Signal, string TypeName, string MethodName, string Detail, int MethodIndex);

public partial class AntiCheatResultsView : UserControl
{
    private readonly string _report;

    public AntiCheatResultsView(Il2CppProgram program, AntiCheatScan scan)
    {
        InitializeComponent();
        var findings = scan.Findings;
        var rows = findings.Select(finding => new AntiCheatRow(
            finding.Signal.ToString(),
            program.TypeName(finding.TypeDef, full: true),
            finding.MethodIndex >= 0 && finding.MethodIndex < program.Methods.Length ? program.Methods[finding.MethodIndex].Name : "",
            finding.Detail,
            finding.MethodIndex)).OrderBy(r => r.TypeName).ThenBy(r => r.MethodName).ToList();
        Grid.ItemsSource = rows;
        int types = findings.Select(f => f.TypeDef).Distinct().Count();
        CountText.Text = rows.Count == 0
            ? "No matches - nothing tripped a known anti-cheat/anti-tamper pattern in the scanned scripts."
            : $"{rows.Count:N0} finding{(rows.Count == 1 ? "" : "s")} across {types:N0} type{(types == 1 ? "" : "s")}";
        _report = AntiCheatReport.ToMarkdown(program, findings);
        if (scan.SkippedMethods.Count == 0) return;
        var skipped = scan.SkippedMethods.Select(method => program.MethodDisplay(program.Methods[method])).ToList();
        CountText.Text += $"\n{skipped.Count:N0} method(s) took too long to decompile and were not checked: {string.Join(", ", skipped.Take(5))}{(skipped.Count > 5 ? ", ..." : "")}";
        _report += "\n## Not checked\n\nThese methods took too long to decompile:\n\n" + string.Join("\n", skipped.Select(name => "- " + name)) + "\n";
    }

    public event Action<int>? NavigateToMethod;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is AntiCheatRow { MethodIndex: >= 0 } r) NavigateToMethod?.Invoke(r.MethodIndex);
    }

    private void OnExportReport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export anti-cheat audit report", Filter = "Markdown (*.md)|*.md|All files (*.*)|*.*", FileName = "anticheat-report.md" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, _report, new System.Text.UTF8Encoding(false)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
