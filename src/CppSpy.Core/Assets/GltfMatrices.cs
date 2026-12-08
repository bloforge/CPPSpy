namespace CppSpy.Core.Assets;

internal static class GltfMatrices
{
    public static float[] FromUnity(float[] rows)
    {
        var columns = new float[rows.Length];
        for (int start = 0; start + 16 <= rows.Length; start += 16)
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                {
                    float value = rows[start + row * 4 + column];
                    columns[start + column * 4 + row] = (row == 0) != (column == 0) ? -value : value;
                }
        return columns;
    }
}
