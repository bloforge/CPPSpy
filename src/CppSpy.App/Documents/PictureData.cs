namespace CppSpy.App.Documents;

public sealed record PictureData(string Name, int Width, int Height, int Format, int MipCount, int ImageCount, bool IsCube, byte[] Rgba);
