using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public interface IAssetAction
{
    string Header { get; }

    bool CanRun(IReadOnlyList<AssetRow> rows);

    Task RunAsync(AssetActionContext context);
}
