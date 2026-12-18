namespace CppSpy.Core.Decompiler;

internal static class UnityConversions
{
    public static bool IsObjectToBoolOrObject(string methodName, bool isStatic, int argCount, string typeNamespace, string typeName) =>
        methodName == "op_Implicit" && isStatic && argCount == 1 && typeNamespace == "UnityEngine" && typeName == "Object";
}
