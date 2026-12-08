using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public interface IAssetViewer
{
    bool CanShow(AssetRow row);

    Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context);
}
