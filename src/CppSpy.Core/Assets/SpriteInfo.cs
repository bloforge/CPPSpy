namespace CppSpy.Core.Assets;

public sealed record SpriteInfo(
    string Name,
    (float X, float Y, float Width, float Height) Rect,
    (float X, float Y, float Width, float Height) TextureRect,
    float PixelsToUnits,
    (float X, float Y) Pivot,
    uint Settings,
    ObjectPointer Texture,
    IReadOnlyList<IReadOnlyList<(float X, float Y)>> Outline)
{
    public const int RotateNone = 0;
    public const int FlipHorizontal = 1;
    public const int FlipVertical = 2;
    public const int Rotate180 = 4;
    public const int Rotate90 = 8;

    private const uint PackedFlag = 0x1;
    private const int RotationShift = 2;
    private const uint RotationMask = 0xF;
    private const uint TightMeshFlag = 0x40;

    public bool IsPacked => (Settings & PackedFlag) != 0;

    public bool IsTightMesh => (Settings & TightMeshFlag) != 0;

    public int PackingRotation => (int)((Settings >> RotationShift) & RotationMask);
}
