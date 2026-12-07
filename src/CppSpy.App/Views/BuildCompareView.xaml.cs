using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CppSpy.Core.Analysis;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Views;

public partial class BuildCompareView : UserControl
{
    private readonly BuildComparison _comparison;
    private readonly MethodDecompiler _old, _new;
    private readonly string _oldName, _newName;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private int _generation;

    public BuildCompareView(BuildComparison comparison, MethodDecompiler oldDecompiler, MethodDecompiler newDecompiler, string oldName, string newName)
    {
        InitializeComponent();
        (_comparison, _old, _new, _oldName, _newName) = (comparison, oldDecompiler, newDecompiler, oldName, newName);
        SummaryText.Text = $"{oldName} compared with this build. {comparison.Summary()}.";
        _debounce.Tick += (_, _) => { _debounce.Stop(); ApplyFilter(); };
        ApplyFilter();
        CodeStatus.Text = "select a method or type to see its code side by side; double-click to open it";
    }

    public event Action<BuildChange>? Navigate;

    private void OnFilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();

    private void OnFilterTextChanged(object sender, TextChangedEventArgs e) { _debounce.Stop(); _debounce.Start(); }

    private void ApplyFilter()
    {
        string text = Filter.Text.Trim();
        ChangeGrid.ItemsSource = _comparison.Changes.Where(change => IsShown(change) && Matches(change, text)).ToList();
    }

    private bool IsShown(BuildChange change)
    {
        if (change.Member == BuildMemberKind.String && ShowStrings.IsChecked != true) return false;
        var box = change.Kind switch { BuildChangeKind.Added => ShowAdded, BuildChangeKind.Removed => ShowRemoved, _ => ShowChanged };
        return box.IsChecked == true;
    }

    private static bool Matches(BuildChange change, string text) =>
        text.Length == 0
        || change.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
        || change.TypeName.Contains(text, StringComparison.OrdinalIgnoreCase)
        || change.Detail.Contains(text, StringComparison.OrdinalIgnoreCase);

    private async void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int generation = ++_generation;
        DiffGrid.ItemsSource = null;
        CodeStatus.Text = "";
        if (ChangeGrid.SelectedItem is not BuildChange change || change.Member == BuildMemberKind.String) return;
        CodeStatus.Text = "decompiling both builds...";
        var rows = await Task.Run(() => LineDiff.Compare(Source(_old, change, change.OldIndex, change.OldType), Source(_new, change, change.NewIndex, change.NewType)));
        if (generation != _generation) return;
        DiffGrid.ItemsSource = rows;
        int different = rows.Count(row => row.Change != "same");
        CodeStatus.Text = different > 0
            ? $"{different:N0} line(s) differ"
            : "the recovered C# is the same; the machine code differs, for example because a field moved or the compiler changed";
        if (rows.Find(row => row.Change != "same") is { } first) DiffGrid.ScrollIntoView(first);
    }

    private static string Source(MethodDecompiler decompiler, BuildChange change, int index, int type)
    {
        bool isMethod = change.Member == BuildMemberKind.Method;
        if ((isMethod ? index : type) < 0) return "";
        var options = new CSharpOptions { Annotations = false, ShowAccessorMethods = true };
        if (isMethod) options.BodyWriter = (method, builder, writer) => decompiler.WriteBody(method, builder, writer);
        try
        {
            var source = new CSharpWriter(decompiler.Program, options);
            return (isMethod ? source.WriteMethod(index) : source.WriteType(type)).Text;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return "cannot write the code: " + exception.Message;
        }
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChangeGrid.SelectedItem is BuildChange change) Navigate?.Invoke(change);
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export build comparison", Filter = "Markdown (*.md)|*.md|All files (*.*)|*.*", FileName = "build-comparison.md" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, _comparison.ToMarkdown(_oldName, _newName), new System.Text.UTF8Encoding(false)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
