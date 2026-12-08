using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SaveEditedBundleAction : IEditSaveAction
{
    public string Header => "Save Edited Bundle...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => true;

    public Task RunAsync(AssetActionContext context) => AssetSaves.SaveBundlesAsync(context);
}
