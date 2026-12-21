namespace CppSpy.Core.Scripting.Runtime;

public enum RuntimeLookupArgumentKind
{
    Previous,
    Text,
    Integer,
    Pointer,
}

public sealed record RuntimeLookupArgument(RuntimeLookupArgumentKind Kind, int Value)
{
    public static RuntimeLookupArgument Previous { get; } = new(RuntimeLookupArgumentKind.Previous, 0);

    public static RuntimeLookupArgument Text(int textIndex) => new(RuntimeLookupArgumentKind.Text, textIndex);

    public static RuntimeLookupArgument Integer(int value) => new(RuntimeLookupArgumentKind.Integer, value);

    public static RuntimeLookupArgument Pointer(ulong address) => new(RuntimeLookupArgumentKind.Pointer, 0) { Address = address };

    public ulong Address { get; init; }
}
