namespace CppSpy.Core.Scripting.Apk;

public sealed record ApkSignatureStatus(bool V1, bool V2, bool V3, string? Problem)
{
    public bool Complete => V1 && V2 && V3;
}
