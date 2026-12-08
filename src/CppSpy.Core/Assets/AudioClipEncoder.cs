using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class AudioClipEncoder
{
    private const int ResourceAlignment = 16;
    private const int PcmCompressionFormat = 0;
    private const int BitsPerSample = 16;

    public static long AlignResource(long offset) => (offset + ResourceAlignment - 1) / ResourceAlignment * ResourceAlignment;

    public static Result<byte[]> Rewrite(byte[] original, bool bigEndian, Pcm16Audio audio, string source, long offset, long size)
    {
        if (source.Length == 0) return Result<byte[]>.Fail("this sound is stored inside its object, so it cannot be replaced yet");
        try
        {
            var cursor = new ByteCursor(original, 0, original.Length, bigEndian);
            string name = cursor.ReadLengthPrefixedString();
            int loadType = cursor.ReadInt32();
            cursor.ReadInt32();
            cursor.ReadInt32();
            cursor.ReadInt32();
            cursor.ReadUInt32();
            bool tracker = cursor.ReadBool();
            cursor.Align4();
            int subsound = cursor.ReadInt32();
            bool preload = cursor.ReadBool();
            bool background = cursor.ReadBool();
            bool legacy3D = cursor.ReadBool();
            cursor.Align4();
            cursor.ReadLengthPrefixedString();
            cursor.ReadInt64();
            cursor.ReadInt64();
            cursor.ReadInt32();
            var tail = original.AsSpan(cursor.Position, original.Length - cursor.Position).ToArray();

            var writer = new Writer(bigEndian);
            writer.Text(name);
            writer.Int(loadType);
            writer.Int(audio.Channels);
            writer.Int(audio.Frequency);
            writer.Int(BitsPerSample);
            writer.Float((float)audio.Data.Length / (audio.Channels * 2) / audio.Frequency);
            writer.Bool(tracker);
            writer.Align();
            writer.Int(subsound);
            writer.Bool(preload);
            writer.Bool(background);
            writer.Bool(legacy3D);
            writer.Align();
            writer.Text(source);
            writer.Long(offset);
            writer.Long(size);
            writer.Int(PcmCompressionFormat);
            writer.Raw(tail);
            return Result<byte[]>.Ok(writer.ToArray());
        }
        catch (AssetFormatException exception)
        {
            return Result<byte[]>.Fail(exception.Message);
        }
    }

    private sealed class Writer(bool bigEndian)
    {
        private readonly List<byte> _bytes = [];

        public void Int(int value) => Put(value, 4);

        public void Long(long value) => Put(value, 8);

        public void Float(float value) => Put(BitConverter.SingleToInt32Bits(value), 4);

        public void Bool(bool value) => _bytes.Add(value ? (byte)1 : (byte)0);

        public void Text(string text)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
            Int(bytes.Length);
            _bytes.AddRange(bytes);
            Align();
        }

        public void Raw(byte[] bytes) => _bytes.AddRange(bytes);

        public void Align()
        {
            while (_bytes.Count % 4 != 0) _bytes.Add(0);
        }

        public byte[] ToArray() => _bytes.ToArray();

        private void Put(long value, int width)
        {
            Span<byte> field = stackalloc byte[8];
            if (width == 4)
            {
                if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(field, (int)value);
                else BinaryPrimitives.WriteInt32LittleEndian(field, (int)value);
            }
            else if (bigEndian) BinaryPrimitives.WriteInt64BigEndian(field, value);
            else BinaryPrimitives.WriteInt64LittleEndian(field, value);
            _bytes.AddRange(field[..width].ToArray());
        }
    }
}
