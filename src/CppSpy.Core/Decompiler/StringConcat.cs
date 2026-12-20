namespace CppSpy.Core.Decompiler;

public static class StringConcat
{
    public static bool IsOperandList(string methodName, IReadOnlyList<string> parameterTypes) =>
        methodName == "Concat" && parameterTypes.Count is >= 2 and <= 4 && parameterTypes.All(type => type == "string");
}
