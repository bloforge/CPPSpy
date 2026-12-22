using ICSharpCode.AvalonEdit.Document;

namespace CppSpy.App.Controls;

public sealed class DiagnosticMark : TextSegment
{
    public required bool IsError { get; init; }

    public required string Message { get; init; }
}
