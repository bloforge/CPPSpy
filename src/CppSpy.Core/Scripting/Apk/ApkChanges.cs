namespace CppSpy.Core.Scripting.Apk;

public sealed record ApkChanges(byte[]? Library = null, byte[]? Metadata = null, IReadOnlyDictionary<string, byte[]>? Assets = null, string? LibraryEntry = null)
{
    public const string ScriptingAssembliesPath = "assets/bin/Data/ScriptingAssemblies.json";

    public static ApkChanges ScriptingAssemblies(byte[] json) => new(Assets: new Dictionary<string, byte[]> { [ScriptingAssembliesPath] = json });

    public ApkChanges Merge(ApkChanges other)
    {
        Dictionary<string, byte[]>? assets = null;
        if (Assets is not null || other.Assets is not null)
        {
            assets = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (Assets is not null) foreach (var (name, data) in Assets) assets[name] = data;
            if (other.Assets is not null) foreach (var (name, data) in other.Assets) assets[name] = data;
        }
        return new ApkChanges(other.Library ?? Library, other.Metadata ?? Metadata, assets, other.LibraryEntry ?? LibraryEntry);
    }
}
