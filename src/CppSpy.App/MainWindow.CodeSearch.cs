using CppSpy.App.Dialogs;

namespace CppSpy.App;

public partial class MainWindow
{
    private void ShowCodeSearch()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        var workspace = _ws;
        var dialog = new CodeSearchDialog(this, program, decompiler, address => { if (workspace == _ws) NavigateTo(address); });
        dialog.Show();
    }
}
