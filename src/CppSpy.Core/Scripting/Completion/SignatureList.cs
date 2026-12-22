namespace CppSpy.Core.Scripting.Completion;

public sealed record SignatureList(int Start, int Argument, IReadOnlyList<string> Signatures);
