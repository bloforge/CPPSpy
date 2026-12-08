using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SaveAsNewApkAction : IEditSaveAction
{
    public string Header => "Save as New APK...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => true;

    public Task RunAsync(AssetActionContext context) => AssetSaves.SaveApkAsync(context);
}
