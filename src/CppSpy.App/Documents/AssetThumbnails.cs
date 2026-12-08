using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class AssetThumbnails(AssetCatalog catalog)
{
    private const int DecodeSide = 256;
    private const int Capacity = 256;
    private const int Workers = 2;

    private readonly Queue<AssetThumbnail> _queue = new();
    private readonly Dictionary<AssetRow, LinkedListNode<KeyValuePair<AssetRow, Loaded>>> _nodes = new();
    private readonly LinkedList<KeyValuePair<AssetRow, Loaded>> _recent = new();
    private int _running;

    public void Replace(IEnumerable<AssetThumbnail> visible)
    {
        _queue.Clear();
        foreach (var item in visible)
        {
            if (!item.Requested) _queue.Enqueue(item);
        }
        while (_running < Workers && _queue.Count > 0)
        {
            _running++;
            _ = RunAsync();
        }
    }

    public void Clear() => _queue.Clear();

    private async Task RunAsync()
    {
        try
        {
            while (_queue.Count > 0)
            {
                var item = _queue.Dequeue();
                if (!item.InView || item.Requested || item.Picture is not null) continue;
                item.Requested = true;
                if (Cached(item.Row) is { } hit)
                {
                    Show(item, hit);
                    continue;
                }
                var row = item.Row;
                var made = await Task.Run(() => Make(row, catalog));
                if (!made.IsOk)
                {
                    item.Detail = made.Error!;
                    continue;
                }
                Store(row, made.Value!);
                Show(item, made.Value!);
            }
        }
        finally
        {
            _running--;
        }
    }

    private static void Show(AssetThumbnail item, Loaded loaded)
    {
        item.Picture = loaded.Picture;
        item.Info = loaded.Info;
    }

    private static Result<Loaded> Make(AssetRow row, AssetCatalog catalog)
    {
        var made = ThumbnailDecoder.Make(row, catalog, DecodeSide);
        if (!made.IsOk) return Result<Loaded>.Fail(made.Error!);
        var image = made.Value!;
        var pixels = image.Image;
        try
        {
            var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, TextureThumbnail.Bgra(pixels), pixels.Width * 4);
            bitmap.Freeze();
            string info = $"{row.Name}  {image.SourceWidth}x{image.SourceHeight}  {image.Format}  {SizeText(row.Object.Size)}";
            return Result<Loaded>.Ok(new Loaded(bitmap, info));
        }
        catch (ArgumentException exception)
        {
            return Result<Loaded>.Fail($"preview failed: {exception.Message}");
        }
    }

    public static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.0} MB",
    };

    private Loaded? Cached(AssetRow row)
    {
        if (!_nodes.TryGetValue(row, out var node)) return null;
        _recent.Remove(node);
        _recent.AddFirst(node);
        return node.Value.Value;
    }

    private void Store(AssetRow row, Loaded loaded)
    {
        if (_nodes.ContainsKey(row)) return;
        _nodes[row] = _recent.AddFirst(new KeyValuePair<AssetRow, Loaded>(row, loaded));
        if (_nodes.Count <= Capacity) return;
        var oldest = _recent.Last!.Value.Key;
        _recent.RemoveLast();
        _nodes.Remove(oldest);
    }

    private sealed record Loaded(ImageSource Picture, string Info);
}
