namespace CppSpy.Core.Analysis;

public sealed record LineDiffRow(string Change, int? OldLine, string OldText, int? NewLine, string NewText);
