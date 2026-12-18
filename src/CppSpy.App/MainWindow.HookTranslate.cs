using System.IO;
using System.Text;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task LoadHooksFromOlderBuildAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var hooks = new OpenFileDialog { Title = "Load hooks", Filter = "CPPSpy hooks (*.hooks.json)|*.hooks.json|All files (*.*)|*.*" };
        if (hooks.ShowDialog(this) != true) return;
        var loaded = Workspace.LoadHookPack(hooks.FileName);
        if (!loaded.IsOk) { MessageBox.Show(this, loaded.Error, "Cannot load hooks", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        var dialog = new OpenFileDialog
        {
            Title = "Choose the older build the hooks were made for (a CPPSpy project, an APK or a libil2cpp.so)",
            Filter = "CPPSpy project, APK or library|*.cppspy;*.apk;*.aab;*.xapk;*.apks;*.apkm;*.so|All files (*.*)|*.*",
            InitialDirectory = _settings.LastFolder,
        };
        if (dialog.ShowDialog(this) != true) return;
        var workspace = _ws;
        string name = Path.GetFileName(dialog.FileName);
        var progress = new Progress<string>(status => { if (workspace == _ws) StatusState.Text = status; });
        SetBusy(true, $"opening {name}...");
        var opened = await Workspace.OpenAsync(dialog.FileName, Prompts, default, progress);
        if (!opened.IsOk)
        {
            SetBusy(false, "could not open the older build");
            MessageBox.Show(this, opened.Error, "Cannot open the older build", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        using var other = opened.Value!;
        if (other.Il2Cpp is null && !await AttachOtherMetadataAsync(other, progress)) { SetBusy(false, "the older build has no metadata"); return; }
        if (workspace != _ws || other.Il2Cpp is not { } olderProgram) return;

        if (loaded.Value!.Any(entry => entry.Kind == HookKind.Field) && workspace.CurrentUsages?.HasFieldAccesses != true) await IndexFieldAccessesAsync();
        if (workspace != _ws) return;

        SetBusy(true, "matching types and methods...");
        var match = await Task.Run(() => BuildMatcher.Match(olderProgram, program));
        if (workspace != _ws) return;

        var translator = new HookTranslator(olderProgram, program, match);
        var keys = new HookKeys(program);
        int applied = 0, matched = 0;
        var failures = new List<string>();
        using (workspace.BeginHookBatch())
        {
            foreach (var entry in loaded.Value!)
            {
                var direct = ApplyPackEntry(program, keys, entry);
                if (direct.IsOk) { applied++; continue; }
                var translation = translator.Translate(entry);
                if (!translation.IsOk) { failures.Add($"{entry.Name}: {direct.Error}"); continue; }
                var outcome = ApplyPackEntry(program, keys, translation.Value!);
                if (outcome.IsOk) { applied++; matched++; }
                else failures.Add($"{entry.Name}: {outcome.Error}");
            }
        }
        Sidebar.RefreshHooks();
        int total = loaded.Value!.Count;
        AfterPatch($"loaded {applied} of {total} hook(s), {matched} found through {name}");
        if (failures.Count == 0) return;
        var report = new StringBuilder($"{applied} of {total} hook(s) were applied; {matched} of them were found by matching {name}. These were not:\n\n");
        foreach (string failure in failures.Take(25)) report.AppendLine(failure);
        if (failures.Count > 25) report.AppendLine($"and {failures.Count - 25} more");
        MessageBox.Show(this, report.ToString(), "Load hooks from older build", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
