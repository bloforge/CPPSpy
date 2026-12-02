namespace CppSpy.Core.Analysis;

public sealed record MethodCalls(int CallerCount, IReadOnlyList<int> Calls, int CallsUnknownMethods, int CallsDeduplicatedMethods, bool DeduplicatedMethod);
