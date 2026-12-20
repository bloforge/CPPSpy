namespace CppSpy.Core.Scripting.Binding;

public sealed record BindOptions(int HookMethod = -1, HookMode HookMode = HookMode.Replace);
