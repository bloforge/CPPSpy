using CppSpy.App.Dialogs;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private void EditNote(ExplorerNode node)
    {
        if (_ws?.Il2Cpp is not { } program || NoteKeyOf(program, node.Tag) is not { } key) return;
        var workspace = _ws;
        string existing = workspace.Notes().GetValueOrDefault(key, "");
        string? text = MultilineDialog.Ask(this, "Note", key, existing, "Leave empty to remove the note.");
        if (text is null) return;
        workspace.SetNote(key, text);
        Sidebar.RefreshTypes();
        StatusState.Text = string.IsNullOrWhiteSpace(text) ? "removed note" : "saved note";
    }

    private static string? NoteKeyOf(Il2CppProgram program, object? tag)
    {
        var keys = new HookKeys(program);
        return tag switch
        {
            TypeTag type => keys.Type(type.TypeDef),
            ScriptTag script => keys.Type(script.TypeDef),
            MethodTag method => keys.Method(program.Methods[method.Method]),
            FieldTag field => keys.Field(field.Field),
            PropertyTag property => keys.Property(property.TypeDef, property.Property),
            _ => null,
        };
    }
}
