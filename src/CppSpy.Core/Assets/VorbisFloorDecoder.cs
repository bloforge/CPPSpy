namespace CppSpy.Core.Assets;

internal static class VorbisFloorDecoder
{
    private static readonly int[] RangeValues = [256, 128, 86, 64];

    public static float[]? Decode(VorbisBitReader reader, VorbisFloor1 floor, IReadOnlyList<VorbisCodebook> books, int size)
    {
        if (!reader.ReadBit()) return null;

        int range = RangeValues[floor.Multiplier - 1];
        int yBits = VorbisBitReader.Ilog((uint)(range - 1));
        int count = floor.XList.Length;
        var y = new int[count];
        y[0] = reader.ReadInt(yBits);
        y[1] = reader.ReadInt(yBits);
        int offset = 2;
        for (int p = 0; p < floor.PartitionClasses.Length; p++)
        {
            int cls = floor.PartitionClasses[p];
            int cdim = floor.ClassDimensions[cls];
            int cbits = floor.ClassSubclasses[cls];
            int csub = (1 << cbits) - 1;
            int cval = cbits > 0 ? books[floor.ClassMasterbooks[cls]].DecodeEntry(reader) : 0;
            for (int j = 0; j < cdim; j++)
            {
                int book = floor.SubclassBooks[cls][cval & csub];
                cval >>= cbits;
                y[offset + j] = book >= 0 ? books[book].DecodeEntry(reader) : 0;
            }
            offset += cdim;
        }

        for (int i = 0; i < count; i++)
        {
            if (y[i] >= range) throw new VorbisFormatException("floor value is out of range");
        }

        var final = new int[count];
        var used = new bool[count];
        final[0] = y[0];
        final[1] = y[1];
        used[0] = true;
        used[1] = true;
        for (int i = 2; i < count; i++)
        {
            int low = floor.LowNeighbors[i];
            int high = floor.HighNeighbors[i];
            int predicted = RenderPoint(floor.XList[low], final[low], floor.XList[high], final[high], floor.XList[i]);
            int value = y[i];
            int highRoom = range - predicted;
            int lowRoom = predicted;
            int room = Math.Min(highRoom, lowRoom) * 2;
            if (value == 0)
            {
                final[i] = predicted;
                continue;
            }
            used[low] = true;
            used[high] = true;
            used[i] = true;
            if (value >= room)
            {
                final[i] = highRoom > lowRoom ? value - lowRoom + predicted : predicted - value + highRoom - 1;
            }
            else
            {
                final[i] = (value & 1) != 0 ? predicted - (value + 1) / 2 : predicted + value / 2;
            }
            final[i] = Math.Clamp(final[i], 0, range - 1);
        }

        return Render(floor, final, used, size);
    }

    private static int RenderPoint(int x0, int y0, int x1, int y1, int x)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        int off = Math.Abs(dy) * (x - x0) / adx;
        return dy < 0 ? y0 - off : y0 + off;
    }

    private static float[] Render(VorbisFloor1 floor, int[] final, bool[] used, int size)
    {
        var curve = new float[size];
        int multiplier = floor.Multiplier;
        int lx = 0;
        int ly = final[0] * multiplier;
        for (int k = 1; k < floor.SortedByX.Length; k++)
        {
            int pos = floor.SortedByX[k];
            if (used[pos])
            {
                int x1 = floor.XList[pos];
                int y1 = final[pos] * multiplier;
                if (lx < size) RenderLine(curve, lx, ly, Math.Min(x1, size), y1);
                lx = x1;
                ly = y1;
            }
            if (lx >= size) break;
        }
        if (lx < size) RenderLine(curve, lx, ly, size, ly);
        return curve;
    }

    private static void RenderLine(float[] curve, int x0, int y0, int x1, int y1)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        int ady = Math.Abs(dy);
        int sy = dy < 0 ? -1 : 1;
        int bas = dy / adx;
        int x = x0;
        int y = y0;
        int err = -adx;
        ady -= Math.Abs(bas) * adx;
        curve[x] = VorbisTables.InverseDb[Math.Clamp(y, 0, 255)];
        while (++x < x1)
        {
            y += bas;
            err += ady;
            if (err >= 0)
            {
                err -= adx;
                y += sy;
            }
            curve[x] = VorbisTables.InverseDb[Math.Clamp(y, 0, 255)];
        }
    }
}
