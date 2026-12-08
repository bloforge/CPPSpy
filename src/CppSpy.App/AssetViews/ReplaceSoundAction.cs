using System.IO;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.AssetViews;

public sealed class ReplaceSoundAction : IAssetAction
{
    public string Header => "Replace sound from WAV...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "AudioClip";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new OpenFileDialog
        {
            Title = "Choose a WAV file",
            Filter = "WAV files (*.wav)|*.wav",
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string path = dialog.FileName;
        context.Status("reading wav...");
        var staged = await Task.Run(() => Stage(context, row, path));
        if (staged.IsOk)
        {
            context.Refresh();
            context.Status($"sound {row.Name} replaced from {Path.GetFileName(path)}");
        }
        else context.Status(staged.Error!);
    }

    private static Result<bool> Stage(AssetActionContext context, AssetRow row, string path)
    {
        try
        {
            return context.Edits.StageSound(row, File.ReadAllBytes(path), context.Catalog.Streams);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }
}
