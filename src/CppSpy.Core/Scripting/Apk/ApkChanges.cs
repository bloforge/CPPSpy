namespace CppSpy.Core.Scripting.Apk;

public sealed record ApkChanges(byte[]? Library = null, byte[]? Metadata = null, IReadOnlyDictionary<string, byte[]>? Assets = null, string? LibraryEntry = null);
