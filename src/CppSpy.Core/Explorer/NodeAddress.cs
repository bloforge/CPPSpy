using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Explorer;

public static class NodeAddress
{
    public static ulong? Of(object? tag, Il2CppProgram? program) => tag switch
    {
        Function function => function.Addr,
        Symbol symbol => NonZero(symbol.Addr != 0 ? symbol.Addr : symbol.PltAddr),
        DetectedString text => text.Addr,
        Section section => section.Addr,
        Segment segment => segment.Addr,
        JniEntry entry => entry.Addr,
        Bookmark bookmark => bookmark.Addr,
        MethodTag method when program is not null && method.Method >= 0 && method.Method < program.Methods.Length => NonZero(program.Methods[method.Method].Address),
        _ => null,
    };

    private static ulong? NonZero(ulong address) => address != 0 ? address : null;
}
