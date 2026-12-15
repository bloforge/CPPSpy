using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using CppSpy.App.Dialogs;
using CppSpy.Core.Analysis;

namespace CppSpy.App;

public partial class MainWindow
{
    private const int PatternHitLimit = 500;

    private async Task CopySignatureAsync()
    {
        if (_ws is null || CurrentFunction() is not { } function) return;
        var image = _ws.Image;
        SetBusy(true, "making signature...");
        var signature = await Task.Run(() => SignatureMaker.Create(image, function.Addr));
        if (!signature.IsOk)
        {
            SetBusy(false, $"failed to make signature: {signature.Error}");
            return;
        }
        try
        {
            Clipboard.SetText(signature.Value!);
            SetBusy(false, "copied signature");
        }
        catch (ExternalException)
        {
            SetBusy(false, "failed to copy signature");
        }
    }

    private async Task FindBytePatternAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        string? text = InputDialog.Ask(this, "Find byte pattern", "Bytes in hex, ?? for any byte:", "",
            "Example: 1F 20 03 D5 ?? ?? ?? 94", t => BytePattern.Parse(t).Error);
        if (text is null) return;
        var pattern = BytePattern.Parse(text).Unwrap();
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "finding byte pattern...");
        try
        {
            var hits = await Task.Run(() => pattern.FindIn(workspace.Image, PatternHitLimit, cancel.Token), cancel.Token);
            if (workspace != _ws) return;
            SetBusy(false, hits.Count switch
            {
                0 => "no match for byte pattern",
                1 => $"found byte pattern at 0x{hits[0]:X}",
                >= PatternHitLimit => $"found {hits.Count:N0}+ matches for byte pattern",
                _ => $"found {hits.Count:N0} matches for byte pattern",
            });
            if (hits.Count == 1) NavigateTo(hits[0]);
            else if (hits.Count > 1 && PickHit(workspace.Image, hits) is { } chosen) NavigateTo(chosen);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "byte pattern search cancelled");
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private ulong? PickHit(CppSpy.Core.BinaryImage image, List<ulong> hits)
    {
        var items = hits.Select(hit => image.Describe(hit) is { } label ? $"0x{hit:X}  {label}" : $"0x{hit:X}").ToList();
        var dialog = new ListChoiceDialog("Byte pattern matches", $"{hits.Count:N0} matches; pick one to open:", items) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Selected is not { } selected) return null;
        return hits[items.IndexOf(selected)];
    }
}
