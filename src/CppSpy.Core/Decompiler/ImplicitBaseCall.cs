namespace CppSpy.Core.Decompiler;

internal static class ImplicitBaseCall
{
    public static bool Matches(string calleeName, int calleeType, int ownerType, bool ownerIsCtor, int argCount) =>
        ownerIsCtor && calleeName == ".ctor" && calleeType != ownerType && argCount == 1;
}
