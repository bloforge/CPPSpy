using System.ComponentModel;
using System.Windows.Media;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class AssetThumbnail(AssetRow row) : INotifyPropertyChanged
{
    private ImageSource? _picture;
    private string _detail = row.TypeName == "Texture2D" ? "loading..." : row.TypeName;

    public event PropertyChangedEventHandler? PropertyChanged;

    public AssetRow Row { get; } = row;

    public string Caption { get; } = row.Name.Length > 0 ? row.Name : row.TypeName;

    public bool Requested { get; set; }

    public ImageSource? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picture)));
        }
    }

    public string Detail
    {
        get => _detail;
        set
        {
            _detail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
        }
    }
}
