using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App;

public partial class MainWindow
{
    private const int CallGraphDepth = 2;
    private const int CallGraphMaxNodes = 300;

    private async Task ShowCallGraphAsync()
    {
        if (_ws is null || CurrentFunction() is not { } function) return;
        var workspace = _ws;
        var result = await BuildCallGraphAsync(workspace, function);
        if (result is null || workspace != _ws) return;
        string key = $"callgraph:{function.Addr:X}";
        if (_tabs.TryGetValue(key, out var stale)) { Tabs.Items.Remove(stale.Tab); _tabs.Remove(key); }
        string note = result.Nodes.Count >= CallGraphMaxNodes
            ? $"Up to {CallGraphDepth} levels each way; the list stops at {CallGraphMaxNodes} functions. Double-click a row to go there."
            : $"Up to {CallGraphDepth} levels each way. Double-click a row to go there.";
        OpenDoc(key, () =>
        {
            var view = new CallGraphView(function.Addr, result, note);
            view.Navigate += address => NavigateTo(address);
            return (view, $"Call graph: {function.DisplayName}");
        }, preview: false);
    }

    private async Task<CallGraphResult?> BuildCallGraphAsync(Workspace workspace, Function function)
    {
        SetBusy(true, $"building call graph of {function.DisplayName}...");
        var result = await Task.Run(() => CallGraphBuilder.Build(workspace.Image, function, CallGraphDepth, CallGraphMaxNodes));
        SetBusy(false, $"call graph of {function.DisplayName}: {result.Nodes.Count:N0} function(s)");
        return workspace == _ws ? result : null;
    }
}
