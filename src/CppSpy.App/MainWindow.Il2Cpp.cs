using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task LoadMetadataDialogAsync()
    {
        if (_ws is null) return;
        string? start = Il2CppLocator.CandidatePaths(_ws.Image.Path.Split("!/")[0]).Select(Path.GetDirectoryName).FirstOrDefault(d => d is not null && Directory.Exists(d));
        var dialog = new OpenFileDialog
        {
            Title = "Select global-metadata.dat",
            Filter = "Unity metadata (global-metadata.dat)|global-metadata.dat|Data files (*.dat)|*.dat|All files (*.*)|*.*",
            InitialDirectory = start ?? _settings.LastFolder,
        };
        if (dialog.ShowDialog(this) == true) await AttachMetadataFromAsync(dialog.FileName);
    }

    public async Task DeobfuscateMetadataAsync()
    {
        if (_ws is null) return;
        var dialog = new OpenFileDialog
        {
            Title = "Select global-metadata.dat to deobfuscate",
            Filter = "Unity metadata (global-metadata.dat)|global-metadata.dat|Data files (*.dat)|*.dat|All files (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == true) await AttachMetadataFromAsync(dialog.FileName);
    }

    private async Task ApplyDeobfuscationMapAsync()
    {
        if (_ws?.Il2Cpp is null) return;
        var dialog = new OpenFileDialog
        {
            Title = "Select deobfuscation map",
            Filter = "Deobfuscation map (*.txt;*.gz)|*.txt;*.gz|All files (*.*)|*.*",
            InitialDirectory = _settings.LastFolder,
        };
        if (dialog.ShowDialog(this) != true) return;
        var workspace = _ws;
        string path = dialog.FileName;
        string name = Path.GetFileName(path);
        SetBusy(true, $"applying {name}...");
        var result = await Task.Run(() => workspace.ApplyDeobfuscationMap(path));
        if (workspace != _ws) return;
        if (!result.IsOk)
        {
            SetBusy(false, $"failed to apply {name}");
            MessageBox.Show(this, result.Error, "Cannot apply deobfuscation map", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var stats = result.Value!;
        CloseTabsOfStaleFunctions();
        RefreshDocuments();
        Sidebar.Attach(workspace);
        _settings.LastFolder = Path.GetDirectoryName(path);
        string message = $"applied {name}: {stats.TypesRenamed:N0} types and {stats.MembersRenamed:N0} members renamed, " +
                         $"{stats.UnknownTypes + stats.UnknownMembers:N0} not found, {stats.SkippedLines:N0} lines skipped";
        SetBusy(false, message + ", building search index...");
        await workspace.BuildSearchIndexAsync();
        if (workspace == _ws) StatusState.Text = message;
    }

    private async Task<(ApplyStats Stats, MetadataRecoveryReport Report)?> RepairAndAttachMetadataAsync(
        Workspace workspace, string path, string originalError, IProgress<string> progress)
    {
        string name = Path.GetFileName(path);
        byte[] raw;
        if (IsPackageMetadata(workspace, path)) raw = workspace.MetadataBytes!;
        else
        {
            try { raw = await File.ReadAllBytesAsync(path); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                SetBusy(false, $"failed to attach {name}");
                MessageBox.Show(this, exception.Message, "Cannot use this metadata", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
        }

        bool damaged = await Task.Run(() => MetadataRecovery.NeedsRepair(raw));
        if (damaged) SetBusy(true, $"repairing {name}...");
        var recovered = await Task.Run(() => MetadataRecovery.Recover(raw, progress));
        if (workspace != _ws) return null;
        if (!recovered.IsOk)
        {
            SetBusy(false, $"failed to attach {name}");
            MessageBox.Show(this, damaged ? recovered.Error : originalError, "Cannot use this metadata", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        var (data, report) = recovered.Value!;

        var attached = await workspace.AttachMetadataAsync(data, path, default, progress);
        if (workspace != _ws) return null;
        if (!attached.IsOk)
        {
            SetBusy(false, $"failed to attach {name}");
            MessageBox.Show(this, damaged ? attached.Error : originalError, "Cannot use this metadata", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        workspace.MarkMetadataRecovered(report);
        return (attached.Value!, report);
    }

    private static bool IsPackageMetadata(Workspace workspace, string path) =>
        workspace.MetadataBytes is not null && string.Equals(path, workspace.MetadataPath, StringComparison.Ordinal) && !File.Exists(path);

    private async Task AttachMetadataFromAsync(string path)
    {
        if (_ws is null) return;
        var workspace = _ws;
        int generation = ++_loadGeneration;
        var progress = new Progress<string>(status => { if (generation == _loadGeneration) StatusState.Text = status; });
        SetBusy(true, "Attaching metadata...");
        try
        {
            var result = IsPackageMetadata(workspace, path)
                ? await workspace.AttachMetadataAsync(workspace.MetadataBytes!, path, default, progress)
                : await workspace.AttachMetadataFileAsync(path, default, progress);
            if (workspace != _ws) return;
            if (!result.IsOk)
            {
                var recovery = await RepairAndAttachMetadataAsync(workspace, path, result.Error!, progress);
                if (recovery is null) return;
                result = Result<ApplyStats>.Ok(recovery.Value.Stats);
            }

            var stats = result.Value!;
            CloseTabsOfStaleFunctions();
            RefreshDocuments();
            Sidebar.Attach(workspace);
            UpdateIl2CppStatus();
            MetaBanner.Visibility = Visibility.Collapsed;
            if (Environment.GetEnvironmentVariable("CPPSPY_SHOT") is null)
            {
                if (_ws?.MetadataRecovery is { Recovered: true }) ShowRecoveryNotice();
                else if (_ws?.Il2Cpp is { LooksBeeByteObfuscated: true }) ShowBeeByteNotice();
            }
            _settings.LastFolder = Path.GetDirectoryName(path);
            string repaired = workspace.MetadataRecovery is { Recovered: true } report
                ? $"repaired {Path.GetFileName(path)}" + (report.Missing.Count > 0 ? $" (not recovered: {string.Join(", ", report.Missing)})" : "") + ". "
                : "";
            SetBusy(false, repaired + $"Metadata attached: {stats.MethodsNamed:N0} methods and {stats.GenericsNamed:N0} generic instantiations named" +
                           (stats.FunctionsCreated > 0 ? $", {stats.FunctionsCreated:N0} functions created" : "") + ". Building search index...");
            await workspace.BuildSearchIndexAsync();
            if (workspace == _ws) StatusState.Text = "ready";
        }
        catch (Exception exception)
        {
            SetBusy(false, $"failed to attach {Path.GetFileName(path)}");
            MessageBox.Show(this, exception.ToString(), "Unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CloseTabsOfStaleFunctions()
    {
        if (_ws is null) return;
        foreach (var entry in _tabs.Values.Where(t => t.Content is FunctionDocument).ToList())
        {
            var functionDocument = (FunctionDocument)entry.Content;
            if (!ReferenceEquals(_ws.Image.FunctionAt(functionDocument.Function.Addr), functionDocument.Function)) { CloseTab(entry); continue; }

            entry.Title.Text = functionDocument.Title;
        }
    }

    private void ExportPatchedMetadata()
    {
        if (_ws?.Il2Cpp is null) return;
        if (_ws.LiteralEdits().Count == 0 &&
            MessageBox.Show(this, "No strings have been replaced. Export an unmodified copy anyway?", "Export", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            return;
        var dialog = new SaveFileDialog { Title = "Export patched global-metadata.dat", Filter = "Unity metadata (global-metadata.dat)|global-metadata.dat|All files (*.*)|*.*", FileName = "global-metadata.patched.dat" };
        if (dialog.ShowDialog(this) != true) return;
        var result = _ws.ExportMetadata(dialog.FileName);
        StatusState.Text = result.IsOk ? $"exported {Path.GetFileName(dialog.FileName)} ({_ws.LiteralEdits().Count} string(s) replaced)" : result.Error!;
    }

    private async Task SaveRepairedMetadataAsync()
    {
        if (_ws?.MetadataBytes is not { } bytes || _ws.MetadataRecovery is not { Recovered: true } recovery) return;
        var dialog = new SaveFileDialog { Title = "Save repaired global-metadata.dat", Filter = "Unity metadata (global-metadata.dat)|global-metadata.dat|All files (*.*)|*.*", FileName = "global-metadata.repaired.dat" };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName, name = Path.GetFileName(path);
        var edits = _ws.LiteralEdits();
        SetBusy(true, $"saving {name}...");
        var saved = await Task.Run(() => WriteAndReadBack(bytes, edits, path));
        if (!saved.IsOk)
        {
            SetBusy(false, $"failed to save {name}");
            MessageBox.Show(this, saved.Error, "Cannot save repaired metadata", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var parsed = saved.Value!;
        string missing = recovery.Missing.Count > 0 ? $"; not recovered: {string.Join(", ", recovery.Missing)}" : "";
        SetBusy(false, $"saved {name} and read it back: {parsed.Types.Length:N0} types, {parsed.Methods.Length:N0} methods{missing}");
    }

    private static Result<Il2CppMetadata> WriteAndReadBack(byte[] bytes, IReadOnlyDictionary<int, string> edits, string path)
    {
        var patched = LiteralPatcher.Apply(bytes, edits);
        if (!patched.IsOk) return Result<Il2CppMetadata>.Fail(patched.Error!);
        try
        {
            File.WriteAllBytes(path, patched.Value!);
            var parsed = MetadataParser.Parse(File.ReadAllBytes(path));
            return parsed.IsOk ? parsed : Result<Il2CppMetadata>.Fail($"saved file does not parse: {parsed.Error}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<Il2CppMetadata>.Fail(exception.Message);
        }
    }

    private void ShowRecoveryNotice()
    {
        if (_ws?.MetadataRecovery is not { Recovered: true } recovery) return;
        string text = "This global-metadata.dat could not be read as it is, so it was repaired:\n\n  - " + string.Join("\n  - ", recovery.Notes) +
                      (recovery.Missing.Count > 0 ? "\n\nNot recovered: " + string.Join(", ", recovery.Missing) : "") +
                      "\n\nUse IL2CPP > Metadata > Save Repaired global-metadata.dat to export a clean copy for other tools.";
        MessageBox.Show(this, text, "Metadata repaired", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowBeeByteNotice()
    {
        const string text = "This build looks BeeByte-obfuscated: private fields, methods and locals were renamed to " +
                             "meaningless capital letters (e.g. BBNBHKBDFMB) at compile time.\n\n" +
                             "Unlike the encrypted-metadata obfuscators CPPSpy repairs, BeeByte doesn't touch the metadata itself - " +
                             "there's no mapping left to recover, so nothing needed fixing to parse this file.\n\n" +
                             "Field names that look BeeByte-shaped are instead shown with a name guessed from their type " +
                             "(e.g. \"obiActor\" for an ObiActor field), with the original kept in a \"// was ...\" comment next to " +
                             "the declaration. These are suggestions, not real names - method names are left alone since there's no " +
                             "reliable signal to guess them from.";
        MessageBox.Show(this, text, "BeeByte-obfuscated names detected", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task ExportAllScriptsAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        await ExportScriptTypeDefsAsync(ExplorerBuilder.AllScriptTypeDefs(program));
    }

    private async Task ExportUnityScriptsAsync()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        var typeDefs = ExplorerBuilder.AllScriptTypeDefs(program);
        if (typeDefs.Count == 0) return;
        var choice = ExportScriptsDialog.AskUnityAssets(this, typeDefs.Count, _settings.LastFolder);
        if (choice is not { } exportChoice) return;

        var workspace = _ws;
        SetBusy(true, "Exporting Unity scripts...");
        var progress = new Progress<string>(status => { if (workspace == _ws) StatusState.Text = status; });
        try
        {
            var exportResult = await Task.Run(() => UnityScriptsExporter.Export(
                program, decompiler, typeDefs, exportChoice.Folder, exportChoice.IncludeBodies, progress));
            if (workspace != _ws) return;
            if (!exportResult.IsOk)
            {
                SetBusy(false, $"failed to export Unity scripts to {PathDisplay.Mask(exportChoice.Folder)}");
                MessageBox.Show(this, exportResult.Error, "Cannot export Unity scripts", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings.LastFolder = exportChoice.Folder;
            var result = exportResult.Value!;
            string message = $"Exported {result.Count:N0} C# file{(result.Count == 1 ? "" : "s")} to {PathDisplay.Mask(result.OutputFolder)}";
            if (result.Errors.Count > 0) message += $" ({result.Errors.Count} export error(s))";
            if (result.SyntaxIssues.Count > 0) message += $"; {result.SyntaxIssues.Count} C# syntax error(s)";
            SetBusy(false, message);

            if (result.Errors.Count > 0 || result.SyntaxIssues.Count > 0)
            {
                var details = result.Errors
                    .Concat(result.SyntaxIssues.Select(issue => $"{issue.FilePath}:{issue.Line}:{issue.Column} ({issue.Id}) {issue.Message}"))
                    .Take(20)
                    .ToList();
                string more = result.Errors.Count + result.SyntaxIssues.Count > details.Count
                    ? $"\n... and {result.Errors.Count + result.SyntaxIssues.Count - details.Count} more"
                    : "";
                MessageBox.Show(this, string.Join("\n", details) + more, "Unity script export completed with diagnostics",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(this,
                    "No C# syntax errors found. Open the project in Unity to check that it compiles.",
                    "Unity scripts exported", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetBusy(false, $"failed to export Unity scripts to {PathDisplay.Mask(exportChoice.Folder)}");
            MessageBox.Show(this, exception.Message, "Cannot write Unity scripts", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ScanAntiCheatAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var typeDefs = ExplorerBuilder.AllScriptTypeDefs(program);
        var workspace = _ws;
        SetBusy(true, "Scanning for anti-cheat checks...");
        var progress = new Progress<string>(status => { if (workspace == _ws) StatusState.Text = status; });
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        try
        {
            var scan = workspace.Decompiler is { } decompiler
                ? await Task.Run(() => AntiCheatScanner.Scan(program, decompiler, typeDefs, progress, cancel.Token))
                : new AntiCheatScan([], []);
            if (workspace != _ws) return;
            SetBusy(false, $"Anti-cheat scan: {scan.Findings.Count:N0} finding(s)" + (scan.MachineCodeMethods.Count > 0 ? $", {scan.MachineCodeMethods.Count:N0} method(s) checked as machine code" : ""));
            OpenAntiCheatResults(program, scan);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "anti-cheat scan cancelled");
        }
        catch (AggregateException exception)
        {
            SetBusy(false, "anti-cheat scan failed: " + (exception.InnerException ?? exception).Message);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
        }
    }

    private void OpenAntiCheatResults(Il2CppProgram program, AntiCheatScan scan)
    {
        if (_tabs.TryGetValue("anticheat", out var stale)) { Tabs.Items.Remove(stale.Tab); _tabs.Remove("anticheat"); }
        OpenDoc("anticheat", () =>
        {
            var view = new AntiCheatResultsView(program, scan);
            view.NavigateToMethod += mi => OpenMethod(mi);
            return (view, $"Anti-Cheat Scan ({scan.Findings.Count})");
        }, preview: false);
    }

    private async Task ExportSelectedScriptsAsync(IReadOnlyList<ExplorerNode> nodes)
    {
        var typeDefs = nodes.Select(n => n.Tag).OfType<ScriptTag>().Select(t => t.TypeDef).Distinct().ToList();
        if (typeDefs.Count > 0) await ExportScriptTypeDefsAsync(typeDefs);
    }

    private async Task ExportScriptTypeDefsAsync(IReadOnlyList<int> typeDefs)
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler || typeDefs.Count == 0) return;
        var choice = ExportScriptsDialog.Ask(this, typeDefs.Count, _settings.LastFolder);
        if (choice is not { } exportChoice) return;
        var workspace = _ws;
        SetBusy(true, "Exporting scripts...");
        var progress = new Progress<string>(status => StatusState.Text = status);
        try
        {
            var exportResult = await Task.Run(() => ScriptExporter.ExportScripts(program, decompiler, typeDefs, exportChoice.Folder, exportChoice.IncludeBodies, progress));
            if (workspace != _ws) return;
            if (!exportResult.IsOk)
            {
                SetBusy(false, $"failed to export to {PathDisplay.Mask(exportChoice.Folder)}");
                MessageBox.Show(this, exportResult.Error, "Cannot export", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _settings.LastFolder = exportChoice.Folder;
            var result = exportResult.Value!;
            string message = $"Exported {result.Count:N0} script{(result.Count == 1 ? "" : "s")} to {PathDisplay.Mask(exportChoice.Folder)}";
            if (result.Errors.Count > 0) message += $" ({result.Errors.Count} failed)";
            SetBusy(false, message);
            if (result.Errors.Count > 0)
            {
                string more = result.Errors.Count > 20 ? $"\n... and {result.Errors.Count - 20} more" : "";
                MessageBox.Show(this, string.Join("\n", result.Errors.Take(20)) + more, "Some scripts could not be exported", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to export to {PathDisplay.Mask(exportChoice.Folder)}");
            MessageBox.Show(this, exception.Message, "Cannot write files", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private Task ExportDumpAsync() => SaveDumpAsync("Export C# dump", "dump.cs", null);

    private Task ExportDumpWithCallersAsync()
    {
        if (_ws is null) return Task.CompletedTask;
        var xRefs = _ws.Image.XRefs;
        var options = new CSharpOptions { CallerCount = method => method.Address == 0 ? 0 : xRefs.To(method.Address).Count(xRef => xRef.Kind == XRefKind.Call) };
        return SaveDumpAsync("Export C# dump with caller counts", "dump-with-callers.cs", options);
    }

    private Task ExportDiffableDumpAsync() => SaveDumpAsync("Export diffable C# dump", "dump-diffable.cs", new CSharpOptions { Diffable = true });

    private async Task ExportDummyDllsAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the dummy DLLs" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;
        SetBusy(true, "exporting dummy DLLs...");
        var progress = new Progress<string>(status => StatusState.Text = status);
        try
        {
            await Task.Run(() => DllExporter.Write(program, folder, new CSharpOptions { CallAnalysis = CallAnalysisProcessingLayer.Process(program) }, progress));
            SetBusy(false, $"exported dummy DLLs to {PathDisplay.Mask(folder)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or AggregateException)
        {
            SetBusy(false, "failed to export dummy DLLs");
            MessageBox.Show(this, exception.Message, "Cannot write DLL files", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task ExportNormalDllsAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the normal DLLs" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "exporting normal DLLs...");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            var report = await Task.Run(() => DllExporter.WriteNormal(program, folder, new CSharpOptions { CallAnalysis = CallAnalysisProcessingLayer.Process(program, cancel.Token) }, progress, cancel.Token), cancel.Token);
            SetBusy(false, $"exported normal DLLs to {PathDisplay.Mask(folder)} ({report.Emitted:N0} methods as il, {report.Stubbed:N0} stubbed)");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "normal DLL export cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or AggregateException)
        {
            SetBusy(false, "failed to export normal DLLs");
            MessageBox.Show(this, exception.Message, "Cannot write DLL files", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task SaveDumpAsync(string title, string fileName, CSharpOptions? options)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new SaveFileDialog { Title = title, Filter = "C# source (*.cs)|*.cs", FileName = fileName };
        if (dialog.ShowDialog(this) != true) return;
        SetBusy(true, $"exporting {Path.GetFileName(dialog.FileName)}...");
        var progress = new Progress<string>(status => StatusState.Text = status);
        try
        {
            await Task.Run(() =>
            {
                using var writer = new StreamWriter(dialog.FileName, false, new System.Text.UTF8Encoding(false));
                Il2CppExporter.WriteDump(program, writer, options, progress);
            });
            SetBusy(false, $"exported {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to export {Path.GetFileName(dialog.FileName)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private CancellationTokenSource? _irDumpCancel;

    private async Task ExportIrDumpAsync()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        var methodIndexes = IrDump.MethodsWithCode(program);
        string question = $"this lifts {methodIndexes.Count:N0} methods and can take a long time;\ncontinue?";
        if (MessageBox.Show(this, question, "Export IR dump", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var dialog = new SaveFileDialog { Title = "Export IR dump", Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*", FileName = "ir-dump.txt" };
        if (dialog.ShowDialog(this) != true) return;

        string path = dialog.FileName;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, $"lifting methods: 0 of {methodIndexes.Count}");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            await Task.Run(() => WriteIrDump(decompiler, program, methodIndexes, path, progress, cancel.Token), cancel.Token);
            SetBusy(false, $"ir dump saved to {PathDisplay.Mask(path)}");
        }
        catch (OperationCanceledException)
        {
            DeletePartial(path);
            SetBusy(false, "ir dump cancelled");
        }
        catch (Exception exception)
        {
            SetBusy(false, $"failed to write {PathDisplay.Mask(path)}: {exception.Message}");
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static void WriteIrDump(MethodDecompiler decompiler, Il2CppProgram program, List<int> methodIndexes, string path,
                                    IProgress<string> progress, CancellationToken cancellationToken)
    {
        using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
        IrDump.Write(decompiler, program, methodIndexes, writer, progress, cancellationToken);
    }

    private static void DeletePartial(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private void OnCancelBusy(object sender, RoutedEventArgs e) => _irDumpCancel?.Cancel();

    internal CancellationTokenSource BeginCancellable(string state)
    {
        var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, state);
        return cancel;
    }

    internal void EndCancellable(CancellationTokenSource cancel, string state)
    {
        if (_irDumpCancel == cancel) _irDumpCancel = null;
        CancelBusy.Visibility = Visibility.Collapsed;
        SetBusy(false, state);
    }

    private async Task ExportTextAsync(string defaultName, string title, string filter, Func<Workspace, string> generate)
    {
        if (_ws is null) return;
        var dialog = new SaveFileDialog { Title = $"Export {title}", Filter = filter, FileName = defaultName };
        if (dialog.ShowDialog(this) != true) return;
        var workspace = _ws;
        string path = dialog.FileName;
        SetBusy(true, $"exporting {Path.GetFileName(path)}...");
        try
        {
            string text = await Task.Run(() => generate(workspace));
            await File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(false));
            SetBusy(false, $"exported {Path.GetFileName(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to export {Path.GetFileName(path)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportText(string defaultName, string title, string filter, Func<Workspace, string> generate)
    {
        if (_ws is null) return;
        var dialog = new SaveFileDialog { Title = $"Export {title}", Filter = filter, FileName = defaultName };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, generate(_ws), new System.Text.UTF8Encoding(false));
            StatusState.Text = $"exported {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
