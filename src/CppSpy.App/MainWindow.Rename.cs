using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private void RenameVariable(CodeRef reference, IReadOnlyList<string> names)
    {
        if (_ws is null || reference.Id < 0 || reference.Name is not { } original) return;
        string current = _ws.Decompiler?.Renames.ForMethod(reference.Id).GetValueOrDefault(original) ?? original;
        var others = names.Where(name => name != original).ToList();
        string? input = InputDialog.Ask(this, "Rename variable", $"New name for {original}", current,
            "Leave empty to restore the original name.",
            text => text.Trim().Length == 0 ? null : VariableRenames.Validate(text.Trim(), others).Error);
        if (input is null || (input.Trim().Length == 0 ? original : input.Trim()) == current) return;
        string before = current == original ? "" : current;
        string after = input.Trim();
        if (!SetVariableName(reference, after, names)) return;
        UndoSteps().Record("rename variable", () => SetVariableName(reference, before, names), () => SetVariableName(reference, after, names));
    }

    private bool SetVariableName(CodeRef reference, string name, IReadOnlyList<string> names)
    {
        if (_ws is null || reference.Name is not { } original) return false;
        var result = _ws.RenameVariable(reference.Id, original, name, names);
        if (!result.IsOk)
        {
            StatusState.Text = result.Error ?? "cannot rename variable";
            return false;
        }
        RefreshDocuments();
        return true;
    }
}
