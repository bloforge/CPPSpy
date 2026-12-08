namespace CppSpy.Core.Assets;

internal static class VorbisResidueDecoder
{
    private const int Passes = 8;

    public static void Decode(VorbisBitReader reader, VorbisResidue residue, IReadOnlyList<VorbisCodebook> books, float[][] vectors, int channels, bool[] skip, int vectorSize, int[][] classes)
    {
        int begin = Math.Min(residue.Begin, vectorSize);
        int end = Math.Min(residue.End, vectorSize);
        int partitionSize = residue.PartitionSize;
        int partitions = (end - begin) / partitionSize;
        if (partitions == 0 || AllSkipped(skip, channels)) return;

        var classBook = books[residue.ClassBook];
        int classwords = classBook.Dimensions;
        for (int j = 0; j < channels; j++)
        {
            if (classes[j].Length < partitions) classes[j] = new int[partitions];
        }

        for (int pass = 0; pass < Passes; pass++)
        {
            int partition = 0;
            while (partition < partitions)
            {
                if (pass == 0) ReadClassifications(reader, residue, classBook, classes, channels, skip, partition, partitions);
                for (int i = 0; i < classwords && partition < partitions; i++, partition++)
                {
                    for (int j = 0; j < channels; j++)
                    {
                        if (skip[j]) continue;
                        int book = residue.Books[classes[j][partition]][pass];
                        if (book < 0) continue;
                        DecodePartition(reader, books[book], residue.Type, vectors[j], begin + partition * partitionSize, partitionSize);
                    }
                }
            }
        }
    }

    private static bool AllSkipped(bool[] skip, int channels)
    {
        for (int j = 0; j < channels; j++)
        {
            if (!skip[j]) return false;
        }
        return true;
    }

    private static void ReadClassifications(VorbisBitReader reader, VorbisResidue residue, VorbisCodebook classBook, int[][] classes, int channels, bool[] skip, int partition, int partitions)
    {
        for (int j = 0; j < channels; j++)
        {
            if (skip[j]) continue;
            int packed = classBook.DecodeEntry(reader);
            for (int i = classBook.Dimensions - 1; i >= 0; i--)
            {
                if (partition + i < partitions) classes[j][partition + i] = packed % residue.Classifications;
                packed /= residue.Classifications;
            }
        }
    }

    private static void DecodePartition(VorbisBitReader reader, VorbisCodebook book, int type, float[] vector, int offset, int partitionSize)
    {
        if (book.Vectors is not { } values) throw new VorbisFormatException("residue codebook has no vector values");
        int dimensions = book.Dimensions;
        if (partitionSize % dimensions != 0) throw new VorbisFormatException("residue partition size is not a multiple of the codebook dimensions");
        int step = partitionSize / dimensions;
        for (int k = 0; k < step; k++)
        {
            int entry = book.DecodeEntry(reader) * dimensions;
            if (type == 0)
            {
                for (int l = 0; l < dimensions; l++) vector[offset + k + l * step] += values[entry + l];
            }
            else
            {
                for (int l = 0; l < dimensions; l++) vector[offset + k * dimensions + l] += values[entry + l];
            }
        }
    }
}
