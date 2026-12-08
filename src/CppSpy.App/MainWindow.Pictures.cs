using CppSpy.App.Documents;
using CppSpy.Core.Assets;

namespace CppSpy.App;

public partial class MainWindow
{
    internal void OpenPicture(AssetRow row, IReadOnlyList<AssetRow> shown, AssetCatalog catalog)
    {
        OpenDoc($"picture:{row.File}:{row.Object.PathId}", () =>
        {
            var document = new PictureDocument(row, shown, catalog);
            return (document, row.Name);
        }, preview: false);
    }
}
