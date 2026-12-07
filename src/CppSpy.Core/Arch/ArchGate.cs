namespace CppSpy.Core.Arch;

public static class ArchGate
{
    public const string Arm64 = "arm64-v8a";

    public static bool IsArm64(BinaryImage image) => image.Arch == Arm64;

    public static string? Refusal(BinaryImage image, string what) =>
        IsArm64(image) ? null : $"{what} needs arm64-v8a code, and this library is {image.Arch}";

    public static void Require(BinaryImage image, string what)
    {
        if (Refusal(image, what) is { } refusal) throw new NotSupportedException(refusal);
    }
}
