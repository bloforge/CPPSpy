using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetPreview
{
    private const int MaxTextChars = 65536;
    private const int MaxHexBytes = 4096;

    public static string Describe(AssetRow row, Il2CppProgram? program = null)
    {
        var file = row.Serialized;
        var obj = row.Object;
        return row.TypeName switch
        {
            "TextAsset" => DescribeText(file.TextAssetBytes(obj)),
            "MonoScript" => DescribeScript(file.MonoScript(obj)),
            "GameObject" => DescribeGameObject(file, obj),
            "MonoBehaviour" => DescribeBehaviour(row, program),
            _ => HexDump(file.ObjectBytes(obj).Value ?? [], MaxHexBytes),
        };
    }

    public static string HexDump(ReadOnlySpan<byte> bytes, int maxBytes)
    {
        int count = Math.Min(bytes.Length, maxBytes);
        var builder = new StringBuilder();
        for (int offset = 0; offset < count; offset += 16)
        {
            builder.Append(offset.ToString("X8")).Append("  ");
            int width = Math.Min(16, count - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i < width) builder.Append(bytes[offset + i].ToString("X2")).Append(' ');
                else builder.Append("   ");
            }
            builder.Append(' ');
            for (int i = 0; i < width; i++)
            {
                byte value = bytes[offset + i];
                builder.Append(value is >= 0x20 and < 0x7F ? (char)value : '.');
            }
            builder.AppendLine();
        }
        if (bytes.Length > count) builder.AppendLine($"... {bytes.Length - count:N0} more bytes");
        return builder.ToString();
    }

    private static string DescribeText(Result<byte[]> bytes)
    {
        if (bytes.Value is not { } value) return bytes.Error!;
        string text = Encoding.UTF8.GetString(value.AsSpan(0, Math.Min(value.Length, MaxTextChars * 4)));
        return text.Length > MaxTextChars ? text[..MaxTextChars] + "\n... (truncated)" : text;
    }

    private static string DescribeScript(MonoScriptInfo? script) =>
        script is null
            ? "script could not be read"
            : $"class: {script.ClassName}\nnamespace: {script.Namespace}\nassembly: {script.AssemblyName}";

    private static string DescribeGameObject(SerializedFile file, SerializedObject obj)
    {
        var components = file.ComponentNames(obj);
        string name = file.ObjectName(obj);
        if (!components.IsOk) return $"name: {name}\n{components.Error}";
        return $"name: {name}\ncomponents:\n" + string.Join('\n', components.Value!.Select(c => "  " + c));
    }

    public static Result<string> ScriptValues(AssetRow row, Il2CppProgram? program)
    {
        if (row.Script is not { } script) return Result<string>.Fail("the script of this object was not found in the loaded files");
        if (program is null) return Result<string>.Fail("no il2cpp metadata is loaded, so the fields of the script are not known");
        var payload = row.Serialized.MonoBehaviour(row.Object);
        if (!payload.IsOk) return Result<string>.Fail(payload.Error!);
        var type = MonoBehaviourReader.FindTypeDef(program, script.AssemblyName, script.Namespace, script.ClassName);
        if (!type.IsOk) return Result<string>.Fail($"{script.ClassName} is not in this build: {type.Error}");
        var value = MonoBehaviourReader.Read(program, type.Value, payload.Value!.Payload, row.Serialized.BigEndian);
        return value.IsOk ? Result<string>.Ok(MonoBehaviourReader.WriteJson(value.Value!)) : Result<string>.Fail(value.Error!);
    }

    private static string DescribeBehaviour(AssetRow row, Il2CppProgram? program)
    {
        var info = row.Serialized.MonoBehaviour(row.Object);
        if (!info.IsOk) return info.Error!;
        var values = ScriptValues(row, program);
        var script = row.Script;
        string header = script is null
            ? "script: not found in the loaded files"
            : $"class: {script.ClassName}\nnamespace: {script.Namespace}\nassembly: {script.AssemblyName}";
        string body = values.IsOk ? values.Value! : values.Error + "\n\n" + HexDump(info.Value!.Payload, MaxHexBytes);
        return $"{header}\nname: {row.Name}\npayload: {info.Value!.Payload.Length:N0} bytes\n\n{body}";
    }
}
