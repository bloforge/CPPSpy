using System.IO;
using System.Windows;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportSceneJsonAsync()
    {
        if (await LoadAssetsAsync() is not { } loaded) return;
        if (loaded.Catalog.Rows.FirstOrDefault(row => row.Object.ClassId == BuildSettingsClassId) is not { } settings)
        {
            StatusState.Text = "no build settings in the loaded files";
            return;
        }
        var scenes = BuildScenes.Read(settings.Serialized);
        if (!scenes.IsOk)
        {
            StatusState.Text = scenes.Error!;
            return;
        }
        var levels = new Dictionary<string, AssetRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in loaded.Catalog.Rows) levels.TryAdd(row.File, row);
        var present = scenes.Value!.Where(scene => levels.ContainsKey(scene.LevelFile)).ToList();
        if (present.Count == 0)
        {
            StatusState.Text = "no scenes from build settings are in the loaded files";
            return;
        }
        var labels = present.Select(scene => $"{scene.Index}  {scene.Name}  {scene.Path}").ToList();
        var choice = new ListChoiceDialog("Export Scene as JSON", "pick the scene to export:", labels) { Owner = this };
        if (choice.ShowDialog() != true || choice.Selected is not { } selected) return;
        var picked = present[labels.IndexOf(selected)];
        var dialog = new SaveFileDialog { Title = "Export scene as JSON", Filter = "JSON (*.json)|*.json|All files (*.*)|*.*", FileName = $"{picked.Name}.scene.json" };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        var level = levels[picked.LevelFile];
        var program = _ws?.Il2Cpp;
        var cancel = BeginCancellable($"exporting {Path.GetFileName(path)}...");
        try
        {
            var result = await Task.Run(() => WriteSceneJson(level, program, path, cancel.Token), cancel.Token);
            if (!result.IsOk) DeletePartial(path);
            EndCancellable(cancel, result.IsOk ? $"exported {result.Value:N0} object(s) to {PathDisplay.Mask(path)}" : result.Error!);
        }
        catch (OperationCanceledException)
        {
            DeletePartial(path);
            EndCancellable(cancel, "scene export cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            EndCancellable(cancel, $"failed to export {PathDisplay.Mask(path)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            cancel.Dispose();
        }
    }

    private static Result<int> WriteSceneJson(AssetRow level, Il2CppProgram? program, string path, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        return SceneJson.Write(level.Serialized, level.File, program, stream, token);
    }
}
