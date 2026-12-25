using System.Globalization;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetPreview
{
    private const int MaxTextChars = 65536;
    private const int MaxHexBytes = 4096;
    private const int MaxChildLines = 50;
    private const int MaxTreeBytes = 1 << 20;

    public static string Describe(AssetRow row, Il2CppProgram? program = null)
    {
        var file = row.Serialized;
        var obj = row.Object;
        return row.TypeName switch
        {
            "TextAsset" => DescribeText(file.TextAssetBytes(obj)),
            "MonoScript" => DescribeScript(file.MonoScript(obj)),
            "GameObject" => DescribeGameObject(file, obj),
            "Transform" or "RectTransform" => DescribeTransform(file, obj),
            "MonoBehaviour" => DescribeBehaviour(row, program),
            "Texture2D" or "Cubemap" => DescribeTexture(row),
            "AudioClip" => DescribeSound(file, obj),
            "Font" => DescribeFont(file, obj),
            _ => DescribeUnknown(file, obj),
        };
    }

    private static string DescribeUnknown(SerializedFile file, SerializedObject obj)
    {
        if (obj.Size <= MaxTreeBytes && TreeObjectReader.Json(file, obj) is { IsOk: true } json)
            return json.Value!.Length > MaxTextChars ? json.Value[..MaxTextChars] + "\n... (truncated)" : json.Value;
        return HexDump(file.ObjectBytes(obj).Value ?? [], MaxHexBytes);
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
        if (!TextAssetContent.IsText(value)) return $"binary data, {value.Length:N0} bytes\n\n" + HexDump(value, MaxHexBytes);
        string text = Encoding.UTF8.GetString(value.AsSpan(0, Math.Min(value.Length, MaxTextChars * 4)));
        return text.Length > MaxTextChars ? text[..MaxTextChars] + "\n... (truncated)" : text;
    }

    private static string DescribeTexture(AssetRow row)
    {
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return bytes.Error!;
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return read.Error!;
        var texture = read.Value!;
        string data = texture.IsStreamed
            ? $"streamed from {texture.StreamPath} at 0x{texture.StreamOffset:X} ({texture.StreamSize:N0} bytes)"
            : $"inline, {texture.DataSize:N0} bytes";
        return $"name: {texture.Name}\nsize: {texture.Width} x {texture.Height}\nformat: {TextureFormats.Name(texture.Format)}\n" +
               $"mip levels: {texture.MipCount}\nimages: {texture.ImageCount}\ndata: {data}";
    }

    private static string DescribeSound(SerializedFile file, SerializedObject obj)
    {
        var read = AudioClipReader.Read(file, obj);
        if (!read.IsOk) return read.Error!;
        var clip = read.Value!;
        string length = clip.Length.ToString("0.##", CultureInfo.InvariantCulture);
        return $"name: {clip.Name}\nlength: {length} seconds\nchannels: {clip.Channels}\nfrequency: {clip.Frequency:N0} Hz\ndata: {clip.Size:N0} bytes" +
               (clip.Source.Length > 0 ? $" in {clip.Source}" : "");
    }

    private static string DescribeFont(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return bytes.Error!;
        var font = FontFile.Extract(bytes.Value!);
        if (!font.IsOk) return DescribeUnknown(file, obj);
        return $"name: {file.ObjectName(obj)}\nembedded font: {FontFile.Extension(font.Value!)[1..]}, {font.Value!.Length:N0} bytes";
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

    private static string DescribeTransform(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return bytes.Error!;
        var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
        if (!info.IsOk) return info.Error!;
        var transform = info.Value!;
        var lines = new List<string>
        {
            $"game object: {GameObjectNameOf(file, transform.GameObject)}",
            $"local position: {FormatVector(transform.LocalPosition.X, transform.LocalPosition.Y, transform.LocalPosition.Z)}",
            $"local rotation: {FormatVector(transform.LocalRotation.X, transform.LocalRotation.Y, transform.LocalRotation.Z, transform.LocalRotation.W)}",
            $"local scale: {FormatVector(transform.LocalScale.X, transform.LocalScale.Y, transform.LocalScale.Z)}",
            "parent: " + (transform.Father.PathId == 0 ? "none (root)" : TransformNameOf(file, transform.Father)),
            $"children: {transform.Children.Count:N0}",
        };
        lines.AddRange(transform.Children.Take(MaxChildLines).Select(child => "  " + TransformNameOf(file, child)));
        if (transform.Children.Count > MaxChildLines) lines.Add($"  ... {transform.Children.Count - MaxChildLines:N0} more");
        return string.Join('\n', lines);
    }

    private static string TransformNameOf(SerializedFile file, ObjectPointer pointer)
    {
        if (!file.ObjectsByPathId.TryGetValue(pointer.PathId, out var target)) return $"missing transform {pointer.PathId}";
        var bytes = file.ObjectBytes(target);
        if (!bytes.IsOk) return $"missing transform {pointer.PathId}";
        var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
        return info.IsOk ? GameObjectNameOf(file, info.Value!.GameObject) : $"missing transform {pointer.PathId}";
    }

    private static string GameObjectNameOf(SerializedFile file, ObjectPointer pointer) =>
        file.ObjectsByPathId.TryGetValue(pointer.PathId, out var target) ? file.ObjectName(target) : $"missing game object {pointer.PathId}";

    private static string FormatVector(params float[] values) =>
        string.Join(", ", values.Select(value => value.ToString("0.###", CultureInfo.InvariantCulture)));

    public static bool DecodesFromTree(AssetRow row) => row.Object.ClassId == 114 && row.Serialized.TypeTreeOf(row.Object) is not null;

    public static Result<string> ScriptValues(AssetRow row, Il2CppProgram? program)
    {
        if (DecodesFromTree(row)) return TreeObjectReader.Json(row.Serialized, row.Object);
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
