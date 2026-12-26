using System.Windows;
using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.App.ViewModels;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Explorer;

namespace CppSpy.App;

public partial class MainWindow
{
    private void HandleAction(FunctionDocument doc, DisasmAction action, InstructionRow? row)
    {
        if (_ws is null) return;
        var function = doc.Function;
        switch (action)
        {
            case DisasmAction.Comment when row is not null:
                {
                    string existing = _ws.Image.Comments.GetValueOrDefault(row.Addr, "");
                    string? text = InputDialog.Ask(this, "Comment", $"Comment for 0x{row.Addr:X}  ({row.AsmText})", existing,
                                                   "Leave empty to remove the comment.");
                    if (text is null) return;
                    ChangeComment(row.Addr, text);
                    break;
                }
            case DisasmAction.Rename:
                RenameFunction(function);
                break;
            case DisasmAction.Bookmark when row is not null:
                {
                    string label = $"{function.DisplayName}{(row.Addr == function.Addr ? "" : $"+0x{row.Addr - function.Addr:X}")}";
                    bool added = ToggleBookmarkUndoable(row.Addr, label);
                    StatusState.Text = added ? $"bookmarked 0x{row.Addr:X}" : $"removed bookmark at 0x{row.Addr:X}";
                    break;
                }
            case DisasmAction.XRefs when row is not null:
                UpdateXRefs(function, row.Addr, preferInstruction: true);
                if (!XRefMenu.IsChecked) { XRefMenu.IsChecked = true; ApplyXRefVisibility(); }
                break;
            case DisasmAction.Cfg:
                doc.ShowView("graph");
                break;
            case DisasmAction.Patch when row is not null:
                {
                    var bytes = PatchDialog.Ask(this, _ws.Image, row.Addr, row.AsmText);
                    if (bytes is not null) ApplyPatch(row.Addr, bytes);
                    break;
                }
            case DisasmAction.Nop when row is not null:
                ApplyPatch(row.Addr, new byte[] { 0x1F, 0x20, 0x03, 0xD5 });
                break;
        }
    }

    private void RenameFunction(Function function)
    {
        if (_ws is null) return;
        string current = function.UserName ?? function.DisplayName;
        string? name = InputDialog.Ask(this, "Rename function", $"New name for {function.Name}", current,
                                       "Leave empty to restore the original name.");
        if (name is null || name.Trim() == current || name.Trim().Length == 0 && function.UserName is null) return;
        ChangeName(function, name);
        StatusState.Text = $"renamed to {function.DisplayName}";
    }

    private void ApplyPatch(ulong address, byte[] bytes)
    {
        if (_ws is null) return;
        var result = _ws.PatchBytes(address, bytes);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot patch", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        AfterPatch($"Patched {bytes.Length} byte(s) at 0x{address:X}");
    }

    private void AfterPatch(string status)
    {
        RefreshDocuments();
        if (_tabs.TryGetValue("hex", out var hex)) ((HexView)hex.Content).Refresh();
        Sidebar.RefreshBinary();
        UpdateProjectStatus();
        StatusState.Text = status;
    }

    private void HexPatchRequested(long offset)
    {
        if (_ws is null) return;
        if (_ws.Image.OffsetToVaddr((ulong)offset) is not { } address)
        {
            StatusState.Text = $"file +0x{offset:X} is not mapped into memory, cannot patch";
            return;
        }
        string initial = _ws.Image.ReadAt(address, 4) is { Length: 4 } m ? Convert.ToHexString(m.Span) : "";
        var bytes = PatchDialog.Ask(this, _ws.Image, address, initial, hexMode: true);
        if (bytes is not null) ApplyPatch(address, bytes);
    }

    private void RevertPatches()
    {
        if (_ws is null || _ws.Image.Patches.Count == 0 && _ws.Hooks().Count == 0) return;
        if (MessageBox.Show(this, $"Revert all {_ws.Image.Patches.Count} patch(es) and {_ws.Hooks().Count} hook(s)?", "Revert patches", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _ws.RevertAllPatches();
        Sidebar.RefreshHooks();
        AfterPatch("All patches reverted");
    }

    private void RevertSelectedPatch(ExplorerNode node)
    {
        if (_ws is null || node.Tag is not Patch patch) return;
        var result = _ws.RevertPatch(patch.Offset);
        if (!result.IsOk) { MessageBox.Show(this, result.Error, "Cannot revert patch", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Sidebar.RefreshBinary();
        AfterPatch($"reverted {patch.Replacement.Length} byte(s) at file offset 0x{patch.Offset:X}");
    }
}
