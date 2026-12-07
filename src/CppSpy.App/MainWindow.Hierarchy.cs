using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private TypeHierarchy? _hierarchy;
    private Il2CppProgram? _hierarchyProgram;

    private async Task ShowTypeHierarchyAsync((int Type, int Method) root)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var (type, method) = root;
        if (type < 0 && method < 0)
        {
            StatusState.Text = "open a type or method, or select one in the sidebar, first";
            return;
        }
        var workspace = _ws;
        if (_hierarchy is null || !ReferenceEquals(_hierarchyProgram, program))
        {
            StatusState.Text = "building type hierarchy...";
            var index = await Task.Run(() => TypeHierarchy.Build(program));
            if (workspace != _ws) return;
            _hierarchy = index;
            _hierarchyProgram = program;
            StatusState.Text = "ready";
        }
        var dialog = new TypeHierarchyDialog(this, program, _hierarchy, type, method, id => OpenType(id), id => OpenMethod(id));
        dialog.Show();
    }

    private static (int Type, int Method) HierarchyRoot(object? tag) => tag switch
    {
        TypeTag type => (type.TypeDef, -1),
        ScriptTag script => (script.TypeDef, -1),
        MethodTag method => (-1, method.Method),
        _ => (-1, -1),
    };

    private (int Type, int Method) CurrentHierarchyRoot()
    {
        if (CurrentTab()?.Content is TypeDocument typeDocument) return (typeDocument.TypeDef, -1);
        if (CurrentTab()?.Content is ScriptDocument scriptDocument) return (scriptDocument.TypeDef, -1);
        if (CurrentFunction() is { } function && _ws?.Il2Cpp is { } program && program.MethodsByAddress.TryGetValue(function.Addr, out var methods) && methods.Count > 0)
            return (-1, methods[0]);
        return HierarchyRoot(Sidebar.SelectedNode?.Tag);
    }
}
