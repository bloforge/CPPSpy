namespace CppSpy.Core.Scripting.Metadata;

public static class InvokerStubBuilder
{
    private const uint BranchX9 = 0xD61F0120u, MoveX9FromX0 = 0xAA0003E9u, MoveX10FromX3 = 0xAA0303EAu, MoveX12FromX1 = 0xAA0103ECu, MoveX0FromX2 = 0xAA0203E0u;
    private const int IntegerRegisters = 8, FloatRegisters = 8, MaxStructFloats = 4;

    public static Result<uint[]> Build(bool instance, IReadOnlyList<ScriptArgument> arguments)
    {
        var words = new List<uint> { MoveX9FromX0, MoveX10FromX3, MoveX12FromX1 };
        if (instance) words.Add(MoveX0FromX2);
        int integers = instance ? 1 : 0, floats = 0;
        for (int i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            uint offset = (uint)(i * 8);
            switch (argument.Kind)
            {
                case ScriptArgumentKind.Reference:
                    if (integers >= IntegerRegisters) return Result<uint[]>.Fail("too many arguments for an invoker stub");
                    words.Add(LoadX(integers++, 10, offset));
                    break;
                case ScriptArgumentKind.Integer32 or ScriptArgumentKind.Integer64:
                    if (integers >= IntegerRegisters) return Result<uint[]>.Fail("too many arguments for an invoker stub");
                    words.Add(LoadX(13, 10, offset));
                    words.Add(argument.Kind == ScriptArgumentKind.Integer32 ? LoadW(integers++, 13, 0) : LoadX(integers++, 13, 0));
                    break;
                case ScriptArgumentKind.Float32 or ScriptArgumentKind.Float64:
                    if (floats >= FloatRegisters) return Result<uint[]>.Fail("too many arguments for an invoker stub");
                    words.Add(LoadX(13, 10, offset));
                    words.Add(argument.Kind == ScriptArgumentKind.Float32 ? LoadS(floats++, 13, 0) : LoadD(floats++, 13, 0));
                    break;
                case ScriptArgumentKind.Float32Struct:
                    if (argument.Count < 1 || argument.Count > MaxStructFloats || floats + argument.Count > FloatRegisters)
                        return Result<uint[]>.Fail("float struct argument does not fit in the invoker stub");
                    words.Add(LoadX(13, 10, offset));
                    for (int lane = 0; lane < argument.Count; lane++) words.Add(LoadS(floats + lane, 13, (uint)(lane * 4)));
                    floats += argument.Count;
                    break;
                default:
                    return Result<uint[]>.Fail("unknown argument kind for an invoker stub");
            }
        }
        if (integers >= IntegerRegisters) return Result<uint[]>.Fail("too many arguments for an invoker stub");
        words.Add(0xAA0C03E0u | (uint)integers);
        words.Add(BranchX9);
        return Result<uint[]>.Ok(words.ToArray());
    }

    private static uint LoadX(int target, int baseRegister, uint offset) => 0xF9400000u | ((offset / 8) << 10) | ((uint)baseRegister << 5) | (uint)target;

    private static uint LoadW(int target, int baseRegister, uint offset) => 0xB9400000u | ((offset / 4) << 10) | ((uint)baseRegister << 5) | (uint)target;

    private static uint LoadS(int target, int baseRegister, uint offset) => 0xBD400000u | ((offset / 4) << 10) | ((uint)baseRegister << 5) | (uint)target;

    private static uint LoadD(int target, int baseRegister, uint offset) => 0xFD400000u | ((offset / 8) << 10) | ((uint)baseRegister << 5) | (uint)target;
}
