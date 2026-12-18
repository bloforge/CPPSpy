using CppSpy.App.Dialogs;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task SuggestFieldNamesAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        StatusState.Text = "finding field names...";
        var suggestions = await Task.Run(() => workspace.SuggestFieldNames());
        if (suggestions.Count == 0)
        {
            StatusState.Text = "no obfuscated field names to suggest";
            return;
        }
        var dialog = new FieldNamesDialog(this, suggestions);
        if (dialog.ShowDialog() != true || dialog.Chosen.Count == 0)
        {
            StatusState.Text = "no field names applied";
            return;
        }
        var chosen = dialog.Chosen;
        var after = chosen.Select(suggestion => (suggestion.Field, suggestion.Key, (string?)suggestion.Suggested)).ToList();
        var before = chosen.Select(suggestion => (suggestion.Field, suggestion.Key, PreviousFieldName(suggestion.Field))).ToList();
        SetFieldNames(after);
        UndoSteps().Record("suggest field names", () => SetFieldNames(before), () => SetFieldNames(after));
    }

    private string? PreviousFieldName(int field) =>
        _ws?.Il2Cpp is { } program && program.Names.FieldOverrides.TryGetValue(field, out string? name) ? name : null;

    private void SetFieldNames(IReadOnlyList<(int Field, string Key, string? Name)> changes)
    {
        _ws?.SetFieldNames(changes);
        RefreshDocuments();
        StatusState.Text = $"set {changes.Count} field name(s)";
    }
}
