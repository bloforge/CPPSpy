namespace CppSpy.Core.Assets;

public sealed record TextureInfo(
    string Name,
    int Width,
    int Height,
    int Format,
    int MipCount,
    int ImageCount,
    int DataSize,
    int DataOffset,
    string StreamPath,
    long StreamOffset,
    uint StreamSize)
{
    public bool IsStreamed => StreamPath.Length > 0;
}
