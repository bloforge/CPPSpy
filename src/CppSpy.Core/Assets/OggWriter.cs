using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class OggWriter
{
    internal sealed record Packet(byte[] Data, long Granule, bool EndsPage);

    private const int MaxSegments = 255;
    private const int PageBodyTarget = 4096;
    private const byte FlagContinued = 0x01;
    private const byte FlagFirstPage = 0x02;
    private const byte FlagLastPage = 0x04;
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Write(uint serial, IReadOnlyList<Packet> packets)
    {
        var output = new MemoryStream();
        var pages = new PageState(output, serial);
        for (int i = 0; i < packets.Count; i++)
        {
            bool last = i == packets.Count - 1;
            pages.AddPacket(packets[i]);
            if (last || packets[i].EndsPage || pages.BodyLength >= PageBodyTarget) pages.Flush(last);
        }
        return output.ToArray();
    }

    internal static uint Crc(ReadOnlySpan<byte> data, uint crc = 0)
    {
        foreach (byte b in data) crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ b) & 0xFF];
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint value = i << 24;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 0x80000000) != 0 ? (value << 1) ^ 0x04C11DB7 : value << 1;
            table[i] = value;
        }
        return table;
    }

    private sealed class PageState(Stream output, uint serial)
    {
        private readonly MemoryStream _body = new();
        private readonly List<byte> _lacing = [];
        private long _granule = -1;
        private bool _continued;
        private bool _firstPage = true;
        private uint _sequence;

        public int BodyLength => (int)_body.Length;

        public void AddPacket(Packet packet)
        {
            int offset = 0;
            int remaining = packet.Data.Length;
            bool firstSegment = true;
            int length;
            do
            {
                if (_lacing.Count == MaxSegments) Flush(last: false, continued: !firstSegment);
                length = Math.Min(remaining, MaxSegments);
                _lacing.Add((byte)length);
                _body.Write(packet.Data, offset, length);
                offset += length;
                remaining -= length;
                firstSegment = false;
            } while (remaining > 0 || length == MaxSegments);
            _granule = packet.Granule;
        }

        public void Flush(bool last, bool continued = false)
        {
            if (_lacing.Count > 0) WritePage(last);
            _continued = continued;
            _lacing.Clear();
            _body.SetLength(0);
        }

        private void WritePage(bool last)
        {
            byte[] body = _body.ToArray();
            byte[] header = new byte[27 + _lacing.Count];
            "OggS"u8.CopyTo(header);
            header[5] = (byte)((_continued ? FlagContinued : 0) | (_firstPage ? FlagFirstPage : 0) | (last ? FlagLastPage : 0));
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(6), _granule < 0 ? ulong.MaxValue : (ulong)_granule);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), serial);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(18), _sequence++);
            header[26] = (byte)_lacing.Count;
            _lacing.CopyTo(header, 27);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(22), Crc(body, Crc(header)));
            output.Write(header);
            output.Write(body);
            _firstPage = false;
        }
    }
}
