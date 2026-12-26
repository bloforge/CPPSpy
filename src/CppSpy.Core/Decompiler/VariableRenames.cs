using System.Text.Json;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class VariableRenames
{
    public const string MetaKey = "variable_renames";

    private readonly Dictionary<int, Dictionary<string, string>> _byMethod = new();

    public static VariableRenames Load(string? json)
    {
        var renames = new VariableRenames();
        if (string.IsNullOrWhiteSpace(json)) return renames;
        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
            if (stored is null) return renames;
            foreach (var (methodKey, names) in stored)
            {
                if (names is null) continue;
                if (!int.TryParse(methodKey, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int methodIndex)) continue;
                foreach (var (original, renamed) in names)
                {
                    if (renamed is not null && renamed != original && Validate(renamed, []).IsOk) renames.Put(methodIndex, original, renamed);
                }
            }
        }
        catch (JsonException)
        {
            return new VariableRenames();
        }
        return renames;
    }

    public string? Save()
    {
        if (_byMethod.Count == 0) return null;
        var stored = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (methodIndex, names) in _byMethod.OrderBy(entry => entry.Key))
            stored[methodIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new Dictionary<string, string>(names, StringComparer.Ordinal);
        return JsonSerializer.Serialize(stored);
    }

    public IReadOnlyDictionary<string, string> ForMethod(int methodIndex) =>
        _byMethod.TryGetValue(methodIndex, out var names) ? names : EmptyNames;

    private static readonly IReadOnlyDictionary<string, string> EmptyNames = new Dictionary<string, string>();

    public static Result<string> Validate(string name, IEnumerable<string> takenNames)
    {
        if (name.Length == 0) return Result<string>.Fail("name is empty");
        if (!IsIdentifier(name)) return Result<string>.Fail("not a valid identifier");
        if (CSharpIdentifier.Escape(name) != name) return Result<string>.Fail("name is a C# keyword");
        if (takenNames.Contains(name, StringComparer.Ordinal)) return Result<string>.Fail("name is already used in this method");
        return Result<string>.Ok(name);
    }

    public Result<string> Rename(int methodIndex, string originalName, string newName, IEnumerable<string> namesInMethod)
    {
        string trimmed = newName.Trim();
        if (trimmed.Length == 0 || trimmed == originalName)
        {
            Remove(methodIndex, originalName);
            return Result<string>.Ok(originalName);
        }
        var taken = namesInMethod.Where(name => name != originalName).ToArray();
        var check = Validate(trimmed, taken);
        if (!check.IsOk) return check;
        Put(methodIndex, originalName, trimmed);
        return Result<string>.Ok(trimmed);
    }

    private void Put(int methodIndex, string originalName, string newName)
    {
        if (!_byMethod.TryGetValue(methodIndex, out var names)) _byMethod[methodIndex] = names = new Dictionary<string, string>(StringComparer.Ordinal);
        names[originalName] = newName;
    }

    private void Remove(int methodIndex, string originalName)
    {
        if (!_byMethod.TryGetValue(methodIndex, out var names)) return;
        names.Remove(originalName);
        if (names.Count == 0) _byMethod.Remove(methodIndex);
    }

    private static bool IsIdentifier(string name)
    {
        if (!(char.IsAsciiLetter(name[0]) || name[0] == '_')) return false;
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }
}
