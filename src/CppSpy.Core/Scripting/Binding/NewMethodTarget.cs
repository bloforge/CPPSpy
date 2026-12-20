namespace CppSpy.Core.Scripting.Binding;

public sealed record NewMethodTarget(int TypeIndex, string TypeName, string Name) : MethodTarget;
