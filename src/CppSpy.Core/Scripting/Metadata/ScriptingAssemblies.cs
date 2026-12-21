using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CppSpy.Core.Scripting.Metadata;

public static class ScriptingAssemblies
{
    public const int GameAssemblyKind = 16;

    public static Result<byte[]> AddAssembly(byte[] json, string name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\0') || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return Result<byte[]>.Fail("assembly name must end in .dll");
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return Result<byte[]>.Fail("ScriptingAssemblies.json is not valid json");
        }
        if (root is not JsonObject document || document["names"] is not JsonArray names || document["types"] is not JsonArray types)
            return Result<byte[]>.Fail("ScriptingAssemblies.json has no names and types arrays");
        if (names.Count != types.Count) return Result<byte[]>.Fail("ScriptingAssemblies.json names and types have different lengths");
        if (names.Any(entry => entry is JsonValue value && value.TryGetValue(out string? listed) && listed == name)) return Result<byte[]>.Fail($"{name} is already listed in ScriptingAssemblies.json");

        names.Add(name);
        types.Add(GameAssemblyKind);
        return Result<byte[]>.Ok(Encoding.UTF8.GetBytes(document.ToJsonString()));
    }
}
