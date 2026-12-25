using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private readonly ToolTip _info = new() { Placement = PlacementMode.Mouse };
    private int _infoGeneration;

    private void InstallInfo()
    {
        _info.PlacementTarget = Editor.TextArea.TextView;
        Editor.TextArea.TextView.MouseHover += OnHover;
        Editor.TextArea.TextView.MouseHoverStopped += (_, _) => CloseInfo();
        Editor.TextArea.TextView.MouseLeave += (_, _) => CloseInfo();
        Editor.Document.Changing += (_, _) => CloseInfo();
        Unloaded += (_, _) => CloseInfo();
    }

    private void OnHover(object sender, MouseEventArgs e)
    {
        if (Editor.GetPositionFromPoint(e.GetPosition(Editor)) is not { } place) return;
        int offset = Editor.Document.GetOffset(place.Location);
        if (HoverText(offset) is null) _ = ShowInfoAsync(offset);
    }

    private async Task ShowInfoAsync(int offset)
    {
        if (_ws.Il2Cpp is not { } program) return;
        int generation = ++_infoGeneration;
        string text = Editor.Text;
        string? info = await Task.Run(() => ScriptCompletion.InfoAt(program, text, offset));
        if (generation != _infoGeneration || info is null || _completion.IsOpen) return;
        _info.Content = info;
        _info.IsOpen = true;
    }

    private void CloseInfo()
    {
        _infoGeneration++;
        _info.IsOpen = false;
    }
}
