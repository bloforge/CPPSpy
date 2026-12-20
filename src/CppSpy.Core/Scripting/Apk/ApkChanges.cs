namespace CppSpy.Core.Scripting.Apk;

public sealed record ApkChanges(string? Library, string? Metadata, IReadOnlyDictionary<string, string>? Assets = null, string? LibraryEntry = null);
