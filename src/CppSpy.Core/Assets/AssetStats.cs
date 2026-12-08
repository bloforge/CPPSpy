namespace CppSpy.Core.Assets;

public static class AssetStats
{
    public sealed record Sound(float Seconds, int Channels, int Frequency, string Codec);

    public sealed record Model(int Vertices, int Triangles);

    private static readonly string[] Codecs = ["PCM", "Vorbis", "ADPCM", "MP3", "VAG", "HEVAG", "XMA", "AAC", "GCADPCM", "ATRAC9"];

    public static Result<Sound> ReadSound(AssetRow row)
    {
        var info = AudioClipReader.Read(row.Serialized, row.Object);
        return info.IsOk
            ? Result<Sound>.Ok(new Sound(info.Value!.Length, info.Value.Channels, info.Value.Frequency, CodecName(info.Value.CompressionFormat)))
            : Result<Sound>.Fail(info.Error!);
    }

    public static Result<Model> ReadModel(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var mesh = MeshReader.Read(row.Serialized, row.Object, streams);
        return mesh.IsOk ? Result<Model>.Ok(ModelOf(mesh.Value!)) : Result<Model>.Fail(mesh.Error!);
    }

    public static Model ModelOf(MeshReader.MeshData mesh) => new(mesh.VertexCount, mesh.Triangles.Count / 3);

    public static string CodecName(int compressionFormat) =>
        compressionFormat >= 0 && compressionFormat < Codecs.Length ? Codecs[compressionFormat] : $"codec {compressionFormat}";
}
