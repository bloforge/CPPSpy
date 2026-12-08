namespace CppSpy.Core.Assets;

internal sealed record VorbisOggStream(List<byte[]> Packets, long LastGranule);

internal static class VorbisOggReader
{
    private const int PageHeaderSize = 27;
    private const int MaxSegments = 255;

    public static Result<VorbisOggStream> Read(byte[] file)
    {
        try
        {
            return Result<VorbisOggStream>.Ok(ReadPackets(file));
        }
        catch (VorbisFormatException exception)
        {
            return Result<VorbisOggStream>.Fail(exception.Message);
        }
    }

    private static VorbisOggStream ReadPackets(byte[] file)
    {
        var packets = new List<byte[]>();
        var packet = new MemoryStream();
        long lastGranule = -1;
        uint serial = 0;
        bool haveSerial = false;
        int position = 0;
        while (position < file.Length)
        {
            if (file.Length - position < PageHeaderSize) throw new VorbisFormatException("ogg page header is truncated");
            if (file[position] != 'O' || file[position + 1] != 'g' || file[position + 2] != 'g' || file[position + 3] != 'S')
                throw new VorbisFormatException("ogg page capture pattern is missing");
            if (file[position + 4] != 0) throw new VorbisFormatException("ogg stream version is not supported");

            long granule = BitConverter.ToInt64(file, position + 6);
            uint pageSerial = BitConverter.ToUInt32(file, position + 14);
            if (!haveSerial)
            {
                serial = pageSerial;
                haveSerial = true;
            }

            int segmentCount = file[position + 26];
            int tableStart = position + PageHeaderSize;
            if (file.Length - tableStart < segmentCount) throw new VorbisFormatException("ogg segment table is truncated");
            int dataStart = tableStart + segmentCount;
            int dataLength = 0;
            for (int i = 0; i < segmentCount; i++) dataLength += file[tableStart + i];
            if (file.Length - dataStart < dataLength) throw new VorbisFormatException("ogg page data is truncated");

            if (pageSerial == serial)
            {
                int data = dataStart;
                for (int i = 0; i < segmentCount; i++)
                {
                    int length = file[tableStart + i];
                    packet.Write(file, data, length);
                    data += length;
                    if (length < MaxSegments)
                    {
                        packets.Add(packet.ToArray());
                        packet.SetLength(0);
                    }
                }
                if (granule != -1) lastGranule = granule;
            }
            position = dataStart + dataLength;
        }
        return new VorbisOggStream(packets, lastGranule);
    }
}
