using System.ComponentModel;
using System.Windows.Media;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class AssetThumbnail(AssetRow row) : INotifyPropertyChanged
{
    private ImageSource? _picture;
    private string _detail = row.TypeName == "Sprite" || TextureImage.CanDecode(row.TypeName) ? "loading..." : $"{row.TypeName}: no preview";
    private int _side = 128;

    public event PropertyChangedEventHandler? PropertyChanged;

    public AssetRow Row { get; } = row;

    public string Caption { get; } = row.Name.Length > 0 ? row.Name : row.TypeName;

    public bool Requested { get; set; }

    public bool InView { get; set; }

    public string? Info { get; set; }

    public int Side
    {
        get => _side;
        set
        {
            _side = value;
            Raise(nameof(Side));
            Raise(nameof(Frame));
        }
    }

    public double Frame => _side + 8;

    public ImageSource? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            Raise(nameof(Picture));
        }
    }

    public string Detail
    {
        get => _detail;
        set
        {
            _detail = value;
            Raise(nameof(Detail));
        }
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
