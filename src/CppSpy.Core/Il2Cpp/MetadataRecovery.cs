namespace CppSpy.Core.Il2Cpp;

public sealed class MetadataRecoveryReport
{
    public List<string> Notes { get; init; } = new();
    public bool Recovered { get; set; }
    public List<string> Missing { get; } = new();
    public string Summary => Recovered ? "Obfuscated metadata was repaired: " + string.Join("; ", Notes.Take(3)) : "Metadata is standard.";
    public void Add(string note) => Notes.Add(note);
}
