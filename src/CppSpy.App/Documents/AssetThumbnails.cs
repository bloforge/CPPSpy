using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class AssetThumbnails(IReadOnlyDictionary<string, StreamSource> streams)
{
    private const int Side = 128;
    private const int Capacity = 256;

    private readonly SemaphoreSlim _gate = new(2);
    private readonly Dictionary<AssetRow, LinkedListNode<KeyValuePair<AssetRow, ImageSource>>> _nodes = new();
    private readonly LinkedList<KeyValuePair<AssetRow, ImageSource>> _recent = new();

    public async Task<Result<ImageSource>> LoadAsync(AssetRow row)
    {
        if (Cached(row) is { } cached) return Result<ImageSource>.Ok(cached);
        Result<ImageSource> made;
        await _gate.WaitAsync();
        try
        {
            made = await Task.Run(() => Make(row, streams));
        }
        finally
        {
            _gate.Release();
        }
        if (made.IsOk) Store(row, made.Value!);
        return made;
    }

    private static Result<ImageSource> Make(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var texture = TextureThumbnail.Make(row, streams, Side);
        if (!texture.IsOk) return Result<ImageSource>.Fail(texture.Error!);
        var fitted = texture.Value!;
        var bitmap = BitmapSource.Create(fitted.Width, fitted.Height, 96, 96, PixelFormats.Bgra32, null, TextureThumbnail.Bgra(fitted), fitted.Width * 4);
        bitmap.Freeze();
        return Result<ImageSource>.Ok(bitmap);
    }

    private ImageSource? Cached(AssetRow row)
    {
        if (!_nodes.TryGetValue(row, out var node)) return null;
        _recent.Remove(node);
        _recent.AddFirst(node);
        return node.Value.Value;
    }

    private void Store(AssetRow row, ImageSource image)
    {
        if (_nodes.ContainsKey(row)) return;
        _nodes[row] = _recent.AddFirst(new KeyValuePair<AssetRow, ImageSource>(row, image));
        if (_nodes.Count <= Capacity) return;
        var oldest = _recent.Last!.Value.Key;
        _recent.RemoveLast();
        _nodes.Remove(oldest);
    }
}
