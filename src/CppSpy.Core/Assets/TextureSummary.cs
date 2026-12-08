namespace CppSpy.Core.Assets;

public sealed record TextureSummary(int Format, int MipCount)
{
    public static Result<TextureSummary> Read(AssetRow row)
    {
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<TextureSummary>.Fail(bytes.Error!);
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return Result<TextureSummary>.Fail(read.Error!);
        return Result<TextureSummary>.Ok(new TextureSummary(read.Value!.Format, read.Value.MipCount));
    }
}
