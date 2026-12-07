using System.Windows.Input;
using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    public static readonly RoutedUICommand ShowTypeHierarchy = new("Type Hierarchy...", nameof(ShowTypeHierarchy), typeof(MainWindow));

    private TypeHierarchy? _hierarchy;
    private Il2CppProgram? _hierarchyProgram;

    private async Task ShowTypeHierarchyAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var (type, method) = HierarchyRoot(program);
        if (type < 0 && method < 0)
        {
            StatusState.Text = "open a type or method first";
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

    private (int Type, int Method) HierarchyRoot(Il2CppProgram program)
    {
        if (CurrentTab()?.Content is TypeDocument typeDocument) return (typeDocument.TypeDef, -1);
        if (CurrentFunction() is { } function && program.MethodsByAddress.TryGetValue(function.Addr, out var methods) && methods.Count > 0)
            return (-1, methods[0]);
        return (-1, -1);
    }
}
