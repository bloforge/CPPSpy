using CppSpy.App.Dialogs;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private sealed record ValueUseResult(string Subject, IReadOnlyList<Use> Uses, string Note);

    private const string ConstantNote = "Constants are matched in the code: MOV and MOVZ/MOVN immediates (one instruction, or MOVZ then MOVK), FMOV float immediates, and LDR literal pool values. Constants built from three or more instructions, or with ADRP, are not found.";
    private const string StringNote = "Lists code that loads this string literal.";
    private const string NameNote = "Calls and references come from the cross-references. Field reads and writes need Analysis > Index Field Reads and Writes.";

    private void ShowValueSearch()
    {
        if (_ws?.Il2Cpp is null) return;
        var dialog = new ValueSearchDialog(this);
        if (dialog.ShowDialog() == true) _ = FindValueUsesAsync(dialog.Value);
    }

    private async Task FindValueUsesAsync(string text)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        SetBusy(true, "finding uses...");
        var found = await Task.Run(() => ValueUses(workspace, program, text));
        if (workspace != _ws) return;
        SetBusy(false, $"{found.Uses.Count:N0} use(s) of {found.Subject}");
        string key = "usages";
        if (_tabs.TryGetValue(key, out var stale)) { Tabs.Items.Remove(stale.Tab); _tabs.Remove(key); }
        OpenDoc(key, () =>
        {
            var view = new UsageResultsView(workspace.Image, found.Subject, found.Uses, found.Note);
            view.Navigate += address => NavigateTo(address);
            return (view, $"Uses: {found.Subject}");
        }, preview: false);
    }

    private static ValueUseResult ValueUses(Workspace workspace, Il2CppProgram program, string text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            string literal = text[1..^1];
            var usages = workspace.EnsureUsages()!;
            var uses = new List<Use>();
            for (int index = 0; index < program.Meta.StringLiterals.Length; index++)
                if (program.Meta.GetStringLiteral(index) == literal) uses.AddRange(usages.StringUses(index));
            return new ValueUseResult(text, Sorted(uses), StringNote);
        }

        if (ConstantQuery.Parse(text) is { } constant)
            return new ValueUseResult(text, ConstantSearch.Find(workspace.Image, constant), ConstantNote);

        var names = SearchPool.Rank(ExplorerBuilder.SearchTypes(program, text, 500).Where(node => node.Tag is MethodTag or FieldTag).ToList(), text, 10);
        var nameUsages = workspace.EnsureUsages()!;
        var collected = new List<Use>();
        foreach (var node in names)
        {
            if (node.Tag is MethodTag method) collected.AddRange(nameUsages.MethodUses(method.Method));
            else if (node.Tag is FieldTag field) collected.AddRange(nameUsages.FieldUses(field.Field));
        }
        string subject = names.Count == 0 ? $"\"{text}\" (no field or method name matches)" : $"names matching \"{text}\" ({names.Count:N0} shown)";
        return new ValueUseResult(subject, Sorted(collected), NameNote);
    }

    private static List<Use> Sorted(IEnumerable<Use> uses) => uses.Distinct().OrderBy(use => use.Site).ToList();
}
