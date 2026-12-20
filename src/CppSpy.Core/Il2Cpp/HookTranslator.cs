using CppSpy.Core.Analysis;

namespace CppSpy.Core.Il2Cpp;

public sealed class HookTranslator
{
    private readonly Il2CppProgram _old, _new;
    private readonly HookKeys _oldKeys, _newKeys;
    private readonly Dictionary<int, int> _oldToNewType, _oldToNewMethod;

    public HookTranslator(Il2CppProgram oldProgram, Il2CppProgram newProgram, BuildMatch match)
    {
        (_old, _new) = (oldProgram, newProgram);
        _oldKeys = new HookKeys(oldProgram);
        _newKeys = new HookKeys(newProgram);
        _oldToNewType = new Dictionary<int, int>();
        foreach (var (newType, oldType) in match.Types) _oldToNewType.TryAdd(oldType, newType);
        _oldToNewMethod = new Dictionary<int, int>();
        foreach (var method in match.Methods) _oldToNewMethod.TryAdd(method.OldMethod, method.NewMethod);
    }

    public Result<HookPackEntry> Translate(HookPackEntry entry)
    {
        switch (entry.Kind)
        {
            case HookKind.Method:
            case HookKind.Custom:
            case HookKind.Calls:
            case HookKind.Scale:
            case HookKind.Argument:
            case HookKind.CSharp:
                if (_oldKeys.FindMethod(entry.Key) is not { } oldMethod) return Result<HookPackEntry>.Fail("method not found in the older build");
                if (!_oldToNewMethod.TryGetValue(oldMethod, out int newMethod)) return Result<HookPackEntry>.Fail("the method has no match in this build");
                return Result<HookPackEntry>.Ok(entry with { Key = _newKeys.Method(_new.Methods[newMethod]) });
            case HookKind.Script:
            case HookKind.Callbacks:
                if (_oldKeys.FindType(entry.Key) is not { } oldType) return Result<HookPackEntry>.Fail("class not found in the older build");
                if (!_oldToNewType.TryGetValue(oldType, out int newType)) return Result<HookPackEntry>.Fail("the class has no match in this build");
                return Result<HookPackEntry>.Ok(entry with { Key = _newKeys.Type(newType) });
            case HookKind.Field:
                if (_oldKeys.FindField(entry.Key) is not { } oldField) return Result<HookPackEntry>.Fail("field not found in the older build");
                return TranslateMember(entry, _old.Index.FieldOwner(oldField), name => _newKeys.FindField(name) is not null, "field");
            case HookKind.Property:
                if (_oldKeys.FindProperty(entry.Key) is not { } oldProperty) return Result<HookPackEntry>.Fail("property not found in the older build");
                return TranslateMember(entry, oldProperty.TypeDef, name => _newKeys.FindProperty(name) is not null, "property");
            default:
                return Result<HookPackEntry>.Fail("this hook is not matched by name");
        }
    }

    private Result<HookPackEntry> TranslateMember(HookPackEntry entry, int oldType, Func<string, bool> existsInNew, string what)
    {
        if (!_oldToNewType.TryGetValue(oldType, out int newType)) return Result<HookPackEntry>.Fail($"the class of the {what} has no match in this build");
        string key = RemapKey(entry.Key, _oldKeys.Type(oldType), _newKeys.Type(newType));
        if (key.Length == 0 || !existsInNew(key)) return Result<HookPackEntry>.Fail($"{what} not found in this build");
        return Result<HookPackEntry>.Ok(entry with { Key = key });
    }

    internal static string RemapKey(string key, string oldType, string newType)
    {
        string prefix = oldType + "::";
        if (!key.StartsWith(prefix, StringComparison.Ordinal)) return "";
        return newType + "::" + key[prefix.Length..];
    }
}
