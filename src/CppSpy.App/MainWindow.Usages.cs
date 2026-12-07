using System.Windows;
using System.Windows.Input;
using CppSpy.App.Views;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task FindUsagesAsync(ExplorerNode node)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        SetBusy(true, "finding usages...");
        var usages = workspace.CurrentUsages ?? await Task.Run(() => workspace.EnsureUsages());
        if (workspace != _ws || usages is null) return;

        string fieldNote = usages.HasFieldAccesses
            ? $"Field reads and writes come from decompiling {usages.MethodsScanned:N0} methods ({usages.MethodsFailed:N0} could not be decompiled), so a use the decompiler missed is not listed."
            : "Field reads and writes are not indexed yet: run IL2CPP > Analyze > Index Field Reads and Writes first. Until then only references to the field's metadata are listed.";
        const string callNote = "Calls and references come from the cross-references: direct calls, tail calls and the metadata slots the code loads. Calls through a vtable or an interface are not listed.";

        (string Subject, IReadOnlyList<Use> Uses, string Note)? query = node.Tag switch
        {
            MethodTag methodTag => (program.MethodDisplay(program.Methods[methodTag.Method]), usages.MethodUses(methodTag.Method), callNote),
            PropertyTag { Method: >= 0 } propertyTag => (program.MethodDisplay(program.Methods[propertyTag.Method]), usages.MethodUses(propertyTag.Method), callNote),
            EventTag { Method: >= 0 } eventTag => (program.MethodDisplay(program.Methods[eventTag.Method]), usages.MethodUses(eventTag.Method), callNote),
            FieldTag fieldTag => (FieldSubject(program, fieldTag.Field), usages.FieldUses(fieldTag.Field), fieldNote),
            TypeTag typeTag => (program.TypeName(typeTag.TypeDef), usages.TypeUses(typeTag.TypeDef), "Lists code that loads the type's class or Type object: object creation, casts, typeof and static member access."),
            ScriptTag scriptTag => (program.TypeName(scriptTag.TypeDef), usages.TypeUses(scriptTag.TypeDef), "Lists code that loads the type's class or Type object: object creation, casts, typeof and static member access."),
            LiteralTag literalTag => ($"string literal #{literalTag.Index}", usages.StringUses(literalTag.Index), "Lists code that loads this string literal."),
            _ => null,
        };
        if (query is not { } found)
        {
            SetBusy(false, "nothing to find usages of");
            return;
        }
        SetBusy(false, $"{found.Uses.Count:N0} usage(s) of {found.Subject}");
        string key = "usages";
        if (_tabs.TryGetValue(key, out var stale)) { Tabs.Items.Remove(stale.Tab); _tabs.Remove(key); }
        OpenDoc(key, () =>
        {
            var view = new UsageResultsView(workspace.Image, found.Subject, found.Uses, found.Note);
            view.Navigate += address => NavigateTo(address);
            return (view, $"Usages: {found.Subject}");
        }, preview: false);
    }

    private async Task GoToStringUseAsync(int literalIndex)
    {
        if (_ws?.Il2Cpp is null) return;
        var workspace = _ws;
        SetBusy(true, "finding where the string is used...");
        var usages = workspace.CurrentUsages ?? await Task.Run(() => workspace.EnsureUsages());
        if (workspace != _ws || usages is null) return;
        var uses = usages.StringUses(literalIndex);
        if (uses.Count == 0)
        {
            SetBusy(false, $"no code loads string literal #{literalIndex}");
            return;
        }
        SetBusy(false, uses.Count == 1
            ? $"string literal #{literalIndex} is used at 0x{uses[0].Site:X}"
            : $"string literal #{literalIndex} is used in {uses.Count:N0} places; showing the first (Find Usages lists all)");
        NavigateTo(uses[0].Site);
    }

    private static string FieldSubject(Il2CppProgram program, int field)
    {
        int owner = Array.FindIndex(program.Meta.Types, t => field >= t.FieldStart && field < t.FieldStart + t.FieldCount);
        return (owner >= 0 ? program.TypeName(owner) + "." : "") + program.FieldDisplayName(field);
    }

    private async Task IndexFieldAccessesAsync()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        int count = program.Methods.Count(m => m.Address != 0);
        string question = $"this decompiles {count:N0} methods to find every field read and write, and can take several minutes;\ncontinue?";
        if (MessageBox.Show(this, question, "Index field reads and writes", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var workspace = _ws;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "indexing field reads and writes...");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            var usages = await Task.Run(() =>
            {
                var index = workspace.EnsureUsages(cancel.Token)!;
                index.ScanFieldAccesses(decompiler, progress, cancel.Token);
                return index;
            }, cancel.Token);
            if (workspace != _ws) return;
            SetBusy(false, $"field reads and writes indexed: {usages.MethodsScanned:N0} methods, {usages.MethodsFailed:N0} could not be decompiled");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "field index cancelled");
        }
        catch (AggregateException exception)
        {
            SetBusy(false, "field index failed: " + (exception.InnerException ?? exception).Message);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
