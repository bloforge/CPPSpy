using System.IO;
using System.Text;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task MatchBuildAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFileDialog
        {
            Title = "Choose the other build (a CPPSpy project, an APK or a libil2cpp.so)",
            Filter = "CPPSpy project, APK or library|*.cppspy;*.apk;*.aab;*.xapk;*.apks;*.apkm;*.so|All files (*.*)|*.*",
            InitialDirectory = _settings.LastFolder,
        };
        if (dialog.ShowDialog(this) != true) return;
        var workspace = _ws;
        var progress = new Progress<string>(status => { if (workspace == _ws) StatusState.Text = status; });
        using var cancel = new CancellationTokenSource();
        _busyCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, $"opening {Path.GetFileName(dialog.FileName)}...");
        try
        {
            await MatchWithAsync(dialog.FileName, workspace, program, progress, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "match cancelled");
        }
        finally
        {
            _busyCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
        }
    }

    private async Task MatchWithAsync(string fileName, Workspace workspace, Il2CppProgram program, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var opened = await Workspace.OpenAsync(fileName, Prompts, cancellationToken, progress);
        if (!opened.IsOk)
        {
            SetBusy(false, "could not open the other build");
            MessageBox.Show(this, opened.Error, "Cannot open the other build", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        using var other = opened.Value!;
        if (other.Il2Cpp is null && !await AttachOtherMetadataAsync(other, progress)) { SetBusy(false, "the other build has no metadata"); return; }
        if (workspace != _ws || other.Il2Cpp is not { } otherProgram) return;

        SetBusy(true, "matching types and methods...");
        var match = await Task.Run(() => BuildMatcher.Match(otherProgram, program, cancellationToken), cancellationToken);
        if (workspace != _ws) return;

        int withCode = program.Methods.Count(m => m.Address != 0);
        int matchedWithCode = match.Methods.Count(m => program.Methods[m.NewMethod].Address != 0);
        var summary = new StringBuilder();
        summary.AppendLine($"Matched {match.Types.Count:N0} of {match.NewTypes:N0} types and {match.Methods.Count:N0} of {match.NewMethods:N0} methods ({matchedWithCode:N0} of {withCode:N0} methods with code).");
        summary.AppendLine();
        foreach (var group in match.TypeHow.Values.GroupBy(h => h).OrderBy(g => g.Key, StringComparer.Ordinal)) summary.AppendLine($"  types by {group.Key}: {group.Count():N0}");
        foreach (var group in match.Methods.GroupBy(m => m.How).OrderBy(g => g.Key, StringComparer.Ordinal)) summary.AppendLine($"  methods by {group.Key}: {group.Count():N0}");
        summary.AppendLine();
        summary.AppendLine("Apply? Types and members whose names differ get the other build's names, and the other build's function renames and comments are copied to the matching functions. Names are matched by structure, so check anything important.");
        if (MessageBox.Show(this, summary.ToString(), "Match with another build", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            SetBusy(false, "match not applied");
            return;
        }

        string map = BuildMatcher.ToDeobfuscationMap(match, otherProgram, program);
        int renamedTypes = 0, renamedMembers = 0;
        if (map.Length > 0)
        {
            var applied = workspace.ApplyDeobfuscationMap(Encoding.UTF8.GetBytes(map));
            if (applied.IsOk) { renamedTypes = applied.Value!.TypesRenamed; renamedMembers = applied.Value.MembersRenamed; }
        }
        var (renames, comments) = CopyAnnotations(other, workspace, match);

        CloseTabsOfStaleFunctions();
        RefreshDocuments();
        Sidebar.Attach(workspace);
        string message = $"matched {match.Types.Count:N0} types and {match.Methods.Count:N0} methods: {renamedTypes:N0} types and {renamedMembers:N0} members renamed, {renames:N0} function renames and {comments:N0} comments copied";
        SetBusy(false, message + ", building search index...");
        await workspace.BuildSearchIndexAsync();
        if (workspace == _ws) StatusState.Text = message;
    }

    private async Task<bool> AttachOtherMetadataAsync(Workspace other, IProgress<string> progress)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select global-metadata.dat for the other build",
            Filter = "Unity metadata (global-metadata.dat)|global-metadata.dat|Data files (*.dat)|*.dat|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return false;
        var attached = await other.AttachMetadataFileAsync(dialog.FileName, default, progress);
        if (attached.IsOk) return true;
        MessageBox.Show(this, attached.Error, "Cannot use this metadata", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private static (int Renames, int Comments) CopyAnnotations(Workspace other, Workspace target, BuildMatch match)
    {
        var otherProgram = other.Il2Cpp!;
        var program = target.Il2Cpp!;
        int renames = 0, comments = 0;
        var commentsByFunction = other.Image.Comments
            .Select(pair => (Function: other.Image.FunctionAt(pair.Key), pair.Key, pair.Value))
            .Where(x => x.Function is not null)
            .GroupBy(x => x.Function!.Addr)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var method in match.Methods)
        {
            ulong oldAddress = otherProgram.Methods[method.OldMethod].Address, newAddress = program.Methods[method.NewMethod].Address;
            if (oldAddress == 0 || newAddress == 0) continue;
            if (other.Image.FunctionAt(oldAddress) is not { } oldFunction || oldFunction.Addr != oldAddress) continue;
            if (target.Image.FunctionAt(newAddress) is not { } newFunction || newFunction.Addr != newAddress) continue;

            if (oldFunction.UserName is { } userName && newFunction.UserName is null)
            {
                target.RenameFunction(newFunction, userName);
                renames++;
            }
            if (!commentsByFunction.TryGetValue(oldAddress, out var functionComments)) continue;
            bool sameSize = oldFunction.Size == newFunction.Size;
            foreach (var (_, address, text) in functionComments)
            {
                ulong offset = address - oldAddress;
                ulong destination = sameSize ? newAddress + offset : newAddress;
                string copied = sameSize || offset == 0 ? text : $"(from the other build, +0x{offset:X}) {text}";
                if (target.Image.Comments.TryGetValue(destination, out var existing))
                {
                    if (existing.Contains(copied, StringComparison.Ordinal)) continue;
                    copied = existing + "\n" + copied;
                }
                target.SetComment(destination, copied);
                comments++;
            }
        }
        return (renames, comments);
    }
}
