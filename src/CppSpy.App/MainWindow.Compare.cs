using System.IO;
using System.Windows;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task CompareBuildsAsync()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        var dialog = new OpenFileDialog
        {
            Title = "Choose the older build (a CPPSpy project, an APK or a libil2cpp.so)",
            Filter = "CPPSpy project, APK or library|*.cppspy;*.apk;*.aab;*.xapk;*.apks;*.apkm;*.so|All files (*.*)|*.*",
            InitialDirectory = _settings.LastFolder,
        };
        if (dialog.ShowDialog(this) != true) return;
        var workspace = _ws;
        string name = Path.GetFileName(dialog.FileName);
        var progress = new Progress<string>(status => { if (workspace == _ws) StatusState.Text = status; });
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, $"opening {name}...");
        try
        {
            var opened = await Workspace.OpenAsync(dialog.FileName, Prompts, cancel.Token, progress);
            if (!opened.IsOk)
            {
                SetBusy(false, "could not open the other build");
                MessageBox.Show(this, opened.Error, "Cannot open the other build", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            using var other = opened.Value!;
            if (other.Il2Cpp is null && !await AttachOtherMetadataAsync(other, progress)) { SetBusy(false, "the other build has no metadata"); return; }
            if (workspace != _ws || other.Il2Cpp is not { } otherProgram) return;

            SetBusy(true, "comparing types, methods and strings...");
            var comparison = await Task.Run(() => BuildComparer.Compare(otherProgram, program, BuildMatcher.Match(otherProgram, program, cancel.Token), cancel.Token), cancel.Token);
            if (workspace != _ws) return;
            SetBusy(false, $"compared {comparison.TypesMatched:N0} types and {comparison.MethodsCompared:N0} methods: {comparison.Changes.Count:N0} difference(s)");
            ShowComparison(comparison, new MethodDecompiler(otherProgram), decompiler, name);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "comparison cancelled");
        }
        catch (AggregateException exception)
        {
            SetBusy(false, "comparison failed: " + (exception.InnerException ?? exception).Message);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowComparison(BuildComparison comparison, MethodDecompiler otherDecompiler, MethodDecompiler decompiler, string name)
    {
        if (_tabs.TryGetValue("compare", out var stale)) CloseTab(stale);
        OpenDoc("compare", () =>
        {
            var view = new BuildCompareView(comparison, otherDecompiler, decompiler, name, StatusFile.Text);
            view.Navigate += change =>
            {
                if (change.Member == BuildMemberKind.Method && change.NewIndex >= 0) OpenMethod(change.NewIndex);
                else if (change.NewType >= 0) OpenType(change.NewType, field: change.Member == BuildMemberKind.Field ? change.NewIndex : -1);
            };
            return (view, $"Compare: {name}");
        }, preview: false);
    }
}
