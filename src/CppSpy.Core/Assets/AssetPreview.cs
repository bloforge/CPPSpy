using System.Text;

namespace CppSpy.Core.Assets;

public static class AssetPreview
{
    private const int MaxTextChars = 65536;
    private const int MaxHexBytes = 4096;

    public static string Describe(AssetRow row)
    {
        var file = row.Serialized;
        var obj = row.Object;
        return row.TypeName switch
        {
            "TextAsset" => DescribeText(file.TextAssetBytes(obj)),
            "MonoScript" => DescribeScript(file.MonoScript(obj)),
            "GameObject" => DescribeGameObject(file, obj),
            "MonoBehaviour" => DescribeBehaviour(file, obj),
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
        if (!bytes.IsOk) return bytes.Error!;
        string text = Encoding.UTF8.GetString(bytes.Value!.AsSpan(0, Math.Min(bytes.Value.Length, MaxTextChars * 4)));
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

    private static string DescribeBehaviour(SerializedFile file, SerializedObject obj)
    {
        var info = file.MonoBehaviour(obj);
        if (!info.IsOk) return info.Error!;
        var script = info.Value!.Script;
        string header = script is null
            ? "script: not resolved in this file"
            : $"class: {script.ClassName}\nnamespace: {script.Namespace}\nassembly: {script.AssemblyName}";
        return $"{header}\nname: {file.ObjectName(obj)}\npayload: {info.Value.Payload.Length:N0} bytes\n\n" +
               HexDump(info.Value.Payload, MaxHexBytes);
    }
}
