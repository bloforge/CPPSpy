namespace CppSpy.Core.Assets;

internal static class Lz4Decoder
{
    public static byte[] Decompress(ReadOnlySpan<byte> input, int decompressedSize)
    {
        if (decompressedSize < 0) throw new AssetFormatException("negative lz4 output size");
        var output = new byte[decompressedSize];
        int src = 0;
        int dst = 0;
        while (true)
        {
            if (src >= input.Length) throw new AssetFormatException("lz4 block ends in the middle of a sequence");
            int token = input[src++];

            int literals = token >> 4;
            if (literals == 15) literals += ReadLength(input, ref src);
            if (literals > input.Length - src || literals > output.Length - dst) throw new AssetFormatException("lz4 literal run is out of range");
            input.Slice(src, literals).CopyTo(output.AsSpan(dst));
            src += literals;
            dst += literals;

            if (src == input.Length) break;

            if (input.Length - src < 2) throw new AssetFormatException("lz4 match offset is cut off");
            int offset = input[src] | (input[src + 1] << 8);
            src += 2;
            if (offset == 0 || offset > dst) throw new AssetFormatException("lz4 match offset points before the output");

            int match = (token & 15) + 4;
            if ((token & 15) == 15) match += ReadLength(input, ref src);
            if (match > output.Length - dst) throw new AssetFormatException("lz4 match runs past the output size");
            if (offset >= match)
            {
                output.AsSpan(dst - offset, match).CopyTo(output.AsSpan(dst));
                dst += match;
            }
            else if (offset == 1)
            {
                output.AsSpan(dst, match).Fill(output[dst - 1]);
                dst += match;
            }
            else
            {
                int copied = 0;
                while (copied < match)
                {
                    int chunk = Math.Min(match - copied, offset + copied);
                    output.AsSpan(dst - offset, chunk).CopyTo(output.AsSpan(dst + copied));
                    copied += chunk;
                }
                dst += match;
            }
        }
        if (dst != output.Length) throw new AssetFormatException("lz4 block is shorter than its declared size");
        return output;
    }

    private static int ReadLength(ReadOnlySpan<byte> input, ref int src)
    {
        int total = 0;
        byte part;
        do
        {
            if (src >= input.Length) throw new AssetFormatException("lz4 length is cut off");
            part = input[src++];
            total += part;
            if (total > int.MaxValue / 2) throw new AssetFormatException("lz4 length is too large");
        } while (part == 255);
        return total;
    }
}
