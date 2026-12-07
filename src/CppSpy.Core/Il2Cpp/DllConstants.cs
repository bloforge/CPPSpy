using AsmResolver.DotNet;

namespace CppSpy.Core.Il2Cpp;

internal static class DllConstants
{
    public static Constant? FromValue(object? value) => value switch
    {
        bool boolean => Constant.FromValue(boolean),
        char character => Constant.FromValue(character),
        sbyte signed8 => Constant.FromValue(signed8),
        byte unsigned8 => Constant.FromValue(unsigned8),
        short signed16 => Constant.FromValue(signed16),
        ushort unsigned16 => Constant.FromValue(unsigned16),
        int signed32 => Constant.FromValue(signed32),
        uint unsigned32 => Constant.FromValue(unsigned32),
        long signed64 => Constant.FromValue(signed64),
        ulong unsigned64 => Constant.FromValue(unsigned64),
        float single => Constant.FromValue(single),
        double real => Constant.FromValue(real),
        string text => Constant.FromValue(text),
        _ => null,
    };
}
