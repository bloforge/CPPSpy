namespace CppSpy.Core.Scripting.Binding;

internal sealed record CursorQuery(string Marker, int Offset, bool Created, string? SignaturesOf);
