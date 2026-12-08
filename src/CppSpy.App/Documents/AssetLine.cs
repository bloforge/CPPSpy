using System.ComponentModel;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class AssetLine(AssetRow row) : INotifyPropertyChanged
{
    private double? _length;
    private int? _channels;
    private int? _frequency;
    private string? _codec;
    private int? _vertices;
    private int? _triangles;

    public event PropertyChangedEventHandler? PropertyChanged;

    public AssetRow Row { get; } = row;

    public bool HasStats { get; private set; }

    public double? Length
    {
        get => _length;
        private set => Set(ref _length, value, nameof(Length));
    }

    public int? Channels
    {
        get => _channels;
        private set => Set(ref _channels, value, nameof(Channels));
    }

    public int? Frequency
    {
        get => _frequency;
        private set => Set(ref _frequency, value, nameof(Frequency));
    }

    public string? Codec
    {
        get => _codec;
        private set => Set(ref _codec, value, nameof(Codec));
    }

    public int? Vertices
    {
        get => _vertices;
        private set => Set(ref _vertices, value, nameof(Vertices));
    }

    public int? Triangles
    {
        get => _triangles;
        private set => Set(ref _triangles, value, nameof(Triangles));
    }

    public void SetSound(AssetStats.Sound sound)
    {
        HasStats = true;
        Length = sound.Seconds;
        Channels = sound.Channels;
        Frequency = sound.Frequency;
        Codec = sound.Codec;
    }

    public void SetModel(AssetStats.Model model)
    {
        HasStats = true;
        Vertices = model.Vertices;
        Triangles = model.Triangles;
    }

    public void MarkUnreadable()
    {
        HasStats = true;
        Codec = "unreadable";
    }

    private void Set<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
