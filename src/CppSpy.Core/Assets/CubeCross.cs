namespace CppSpy.Core.Assets;

public static class CubeCross
{
    public const long MaxBytes = 512L * 1024 * 1024;

    private static readonly (int Column, int Row)[] Cells =
    [
        (2, 1),
        (0, 1),
        (1, 0),
        (1, 2),
        (1, 1),
        (3, 1),
    ];

    public static string FaceName(int face) => face switch
    {
        0 => "+x",
        1 => "-x",
        2 => "+y",
        3 => "-y",
        4 => "+z",
        5 => "-z",
        _ => $"face {face}",
    };

    public static Result<byte[]> Compose(IReadOnlyList<byte[]> faces, int side)
    {
        if (faces.Count != 6) return Result<byte[]>.Fail("a cube needs six faces");
        if (side <= 0) return Result<byte[]>.Fail("cube faces have no size");
        long faceBytes = (long)side * side * 4;
        if (faces.Any(face => face.Length != faceBytes)) return Result<byte[]>.Fail("cube faces differ in size");
        long crossBytes = (long)side * 4 * side * 3 * 4;
        if (crossBytes > MaxBytes) return Result<byte[]>.Fail($"cube cross of {side} pixels a face is too large");
        int width = side * 4;
        var result = new byte[crossBytes];
        for (int face = 0; face < 6; face++)
        {
            var (column, row) = Cells[face];
            for (int y = 0; y < side; y++)
            {
                int source = y * side * 4;
                int target = ((row * side + y) * width + column * side) * 4;
                Array.Copy(faces[face], source, result, target, side * 4);
            }
        }
        return Result<byte[]>.Ok(result);
    }
}
