using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class MonoBehaviourEditor
{
    private const string PackedColor = "UnityEngine.Color32";

    public static Result<AssetValue> Decode(AssetRow row, Il2CppProgram program)
    {
        if (row.TypeName != "MonoBehaviour") return Result<AssetValue>.Fail("object is not a MonoBehaviour");
        if (row.Script is not { } script) return Result<AssetValue>.Fail("the script of this object was not found in the loaded files");
        var payload = row.Serialized.MonoBehaviour(row.Object);
        if (!payload.IsOk) return Result<AssetValue>.Fail(payload.Error!);
        var type = MonoBehaviourReader.FindTypeDef(program, script.AssemblyName, script.Namespace, script.ClassName);
        if (!type.IsOk) return Result<AssetValue>.Fail($"{script.ClassName} is not in this build: {type.Error}");
        var value = MonoBehaviourReader.Read(program, type.Value, payload.Value!.Payload, row.Serialized.BigEndian);
        if (!value.IsOk) return Result<AssetValue>.Fail(value.Error!);
        if (value.Value!.Notes is { Count: > 0 } notes) return Result<AssetValue>.Fail($"not every field could be decoded: {notes[0]}");
        return Result<AssetValue>.Ok(value.Value);
    }

    public static Result<byte[]> Apply(AssetRow row, AssetValue root, string json)
    {
        if (row.TypeName != "MonoBehaviour") return Result<byte[]>.Fail("object is not a MonoBehaviour");
        var info = row.Serialized.MonoBehaviour(row.Object);
        if (!info.IsOk) return Result<byte[]>.Fail(info.Error!);
        bool big = row.Serialized.BigEndian;
        var original = info.Value!.Payload;
        var unchanged = Encode(root, big);
        if (!unchanged.IsOk) return Result<byte[]>.Fail(unchanged.Error!);
        if (!unchanged.Value!.AsSpan().SequenceEqual(original))
            return Result<byte[]>.Fail("the decoded values do not encode back to the original bytes, so this object cannot be edited");

        var edited = FromJson(root, json, big);
        if (!edited.IsOk) return Result<byte[]>.Fail(edited.Error!);
        var payload = Encode(edited.Value!, big);
        if (!payload.IsOk) return Result<byte[]>.Fail(payload.Error!);

        var objectBytes = row.Serialized.ObjectBytes(row.Object);
        if (!objectBytes.IsOk) return Result<byte[]>.Fail(objectBytes.Error!);
        int headerLength = objectBytes.Value!.Length - original.Length;
        var result = new byte[headerLength + payload.Value!.Length];
        objectBytes.Value.AsSpan(0, headerLength).CopyTo(result);
        payload.Value.CopyTo(result, headerLength);
        return Result<byte[]>.Ok(result);
    }

    internal static Result<byte[]> Encode(AssetValue root, bool big)
    {
        if (root.Notes is { Count: > 0 }) return Result<byte[]>.Fail("the object has notes, so it cannot be re-encoded");
        var output = new List<byte>();
        var failure = Write(output, root, big, packed: false);
        return failure is null ? Result<byte[]>.Ok(output.ToArray()) : Result<byte[]>.Fail(failure);
    }

    private static string? Write(List<byte> output, AssetValue value, bool big, bool packed)
    {
        switch (value.Kind)
        {
            case AssetKind.Struct:
                bool childPacked = value.Type == PackedColor;
                foreach (var child in value.Children ?? [])
                    if (Write(output, child, big, childPacked) is { } failure) return failure;
                return null;
            case AssetKind.PPtr:
                var pptr = (Dictionary<string, object?>)value.Value!;
                AddInt(output, Convert.ToInt64(pptr["fileId"], CultureInfo.InvariantCulture), 4, big);
                AddInt(output, Convert.ToInt64(pptr["pathId"], CultureInfo.InvariantCulture), 8, big);
                return null;
            case AssetKind.Array:
                var children = value.Children ?? [];
                AddInt(output, children.Count, 4, big);
                foreach (var child in children)
                    if (Write(output, child, big, packed: true) is { } failure) return failure;
                Pad4(output);
                return null;
            case AssetKind.String:
                byte[] text = Encoding.UTF8.GetBytes((string)value.Value!);
                AddInt(output, text.Length, 4, big);
                output.AddRange(text);
                Pad4(output);
                return null;
            case AssetKind.Bool:
                output.Add(((bool)value.Value!) ? (byte)1 : (byte)0);
                break;
            case AssetKind.F32:
                AddInt(output, BitConverter.SingleToInt32Bits(Convert.ToSingle(value.Value, CultureInfo.InvariantCulture)), 4, big);
                break;
            case AssetKind.F64:
                AddInt(output, BitConverter.DoubleToInt64Bits(Convert.ToDouble(value.Value, CultureInfo.InvariantCulture)), 8, big);
                break;
            case AssetKind.U64:
                AddInt(output, unchecked((long)Convert.ToUInt64(value.Value, CultureInfo.InvariantCulture)), 8, big);
                break;
            case AssetKind.I64:
                AddInt(output, Convert.ToInt64(value.Value, CultureInfo.InvariantCulture), 8, big);
                break;
            case AssetKind.I8 or AssetKind.U8:
                AddInt(output, Convert.ToInt64(value.Value, CultureInfo.InvariantCulture), 1, big);
                break;
            case AssetKind.I16 or AssetKind.U16:
                AddInt(output, Convert.ToInt64(value.Value, CultureInfo.InvariantCulture), 2, big);
                break;
            case AssetKind.I32 or AssetKind.U32:
                AddInt(output, Convert.ToInt64(value.Value, CultureInfo.InvariantCulture), 4, big);
                break;
            default:
                return $"{value.Name} has no known serialized layout";
        }
        if (!packed && value.Kind is AssetKind.Bool or AssetKind.I8 or AssetKind.U8 or AssetKind.I16 or AssetKind.U16) Pad4(output);
        return null;
    }

    internal static Result<AssetValue> FromJson(AssetValue template, string json, bool big)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                return Result<AssetValue>.Fail("the json needs a \"type\" and \"fields\"");
            if (type.GetString() != template.Type) return Result<AssetValue>.Fail($"the json is for {type.GetString()}, not {template.Type}");
            if (!root.TryGetProperty("fields", out var fields)) return Result<AssetValue>.Fail("the json has no \"fields\"");
            return Match(template, fields, template.Name, big);
        }
        catch (JsonException exception)
        {
            return Result<AssetValue>.Fail($"the json is not valid: {exception.Message}");
        }
    }

    private static Result<AssetValue> Match(AssetValue template, JsonElement element, string path, bool big)
    {
        switch (template.Kind)
        {
            case AssetKind.Struct:
                return MatchStruct(template, element, path, big);
            case AssetKind.Array:
                return MatchArray(template, element, path, big);
            case AssetKind.PPtr:
                return MatchPPtr(template, element, path);
            case AssetKind.String:
                if (element.ValueKind != JsonValueKind.String) return Fail(path, "expected a string");
                return Ok(template, element.GetString()!);
            case AssetKind.Bool:
                if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Fail(path, "expected true or false");
                return Ok(template, element.ValueKind == JsonValueKind.True);
            case AssetKind.F32 or AssetKind.F64:
                return MatchFloat(template, element, path);
            case AssetKind.U64:
                if (element.ValueKind != JsonValueKind.Number || !element.TryGetUInt64(out ulong unsigned)) return Fail(path, "expected a whole number from 0 to 18446744073709551615");
                return Ok(template, unsigned);
            case AssetKind.I64:
                if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out long signed)) return Fail(path, "expected a whole number");
                return Ok(template, signed);
            case AssetKind.I8 or AssetKind.U8 or AssetKind.I16 or AssetKind.U16 or AssetKind.I32 or AssetKind.U32:
                return MatchInteger(template, element, path);
            default:
                return Fail(path, "has no known serialized layout");
        }
    }

    private static Result<AssetValue> MatchStruct(AssetValue template, JsonElement element, string path, bool big)
    {
        if (element.ValueKind != JsonValueKind.Object) return Fail(path, "expected an object");
        var children = template.Children ?? [];
        var names = new HashSet<string>(children.Select(child => child.Name), StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
            if (!names.Contains(property.Name)) return Fail(path, $"unknown field {property.Name}");
        var values = new List<AssetValue>(children.Count);
        foreach (var child in children)
        {
            if (!element.TryGetProperty(child.Name, out var item)) return Fail(path, $"missing field {child.Name}");
            var matched = Match(child, item, $"{path}.{child.Name}", big);
            if (!matched.IsOk) return matched;
            values.Add(matched.Value!);
        }
        return Result<AssetValue>.Ok(template with { Children = values, Notes = null });
    }

    private static Result<AssetValue> MatchArray(AssetValue template, JsonElement element, string path, bool big)
    {
        if (element.ValueKind != JsonValueKind.Array) return Fail(path, "expected an array");
        var children = template.Children ?? [];
        if (element.GetArrayLength() != children.Count) return Fail(path, $"the length must stay {children.Count}");
        var values = new List<AssetValue>(children.Count);
        int index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var matched = Match(children[index], item, $"{path}[{index}]", big);
            if (!matched.IsOk) return matched;
            values.Add(matched.Value!);
            index++;
        }
        return Result<AssetValue>.Ok(template with { Children = values, Notes = null });
    }

    private static Result<AssetValue> MatchPPtr(AssetValue template, JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object) return Fail(path, "expected an object with fileId and pathId");
        int count = 0;
        foreach (var _ in element.EnumerateObject()) count++;
        if (count != 2 || !element.TryGetProperty("fileId", out var fileId) || !element.TryGetProperty("pathId", out var pathId))
            return Fail(path, "expected exactly fileId and pathId");
        if (fileId.ValueKind != JsonValueKind.Number || !fileId.TryGetInt64(out long file) || file < int.MinValue || file > int.MaxValue)
            return Fail(path, "fileId is not a 32-bit whole number");
        if (pathId.ValueKind != JsonValueKind.Number || !pathId.TryGetInt64(out long path64)) return Fail(path, "pathId is not a whole number");
        var value = new Dictionary<string, object?> { ["fileId"] = (int)file, ["pathId"] = path64 };
        return Ok(template, value);
    }

    private static Result<AssetValue> MatchFloat(AssetValue template, JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.String && element.GetString() is { } special && special is "NaN" or "Infinity" or "-Infinity")
        {
            double parsed = double.Parse(special, CultureInfo.InvariantCulture);
            return Ok(template, template.Kind == AssetKind.F32 ? (object)(float)parsed : parsed);
        }
        if (element.ValueKind != JsonValueKind.Number) return Fail(path, "expected a number");
        double real = element.GetDouble();
        if (template.Kind == AssetKind.F32)
        {
            if (Math.Abs(real) > float.MaxValue) return Fail(path, "is out of range for a float");
            return Ok(template, (float)real);
        }
        return Ok(template, real);
    }

    private static Result<AssetValue> MatchInteger(AssetValue template, JsonElement element, string path)
    {
        var (min, max) = template.Kind switch
        {
            AssetKind.I8 => (-128L, 127L),
            AssetKind.U8 => (0L, 255L),
            AssetKind.I16 => ((long)short.MinValue, (long)short.MaxValue),
            AssetKind.U16 => (0L, (long)ushort.MaxValue),
            AssetKind.I32 => ((long)int.MinValue, (long)int.MaxValue),
            _ => (0L, (long)uint.MaxValue),
        };
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out long number)) return Fail(path, "expected a whole number");
        if (number < min || number > max) return Fail(path, $"{number} is out of range {min} to {max}");
        object value = template.Kind switch
        {
            AssetKind.I8 => (sbyte)number,
            AssetKind.U8 => (byte)number,
            AssetKind.I16 => (short)number,
            AssetKind.U16 => (ushort)number,
            AssetKind.I32 => (int)number,
            _ => (uint)number,
        };
        return Ok(template, value);
    }

    private static Result<AssetValue> Ok(AssetValue template, object? value) =>
        Result<AssetValue>.Ok(template with { Value = value, Children = null, Notes = null });

    private static Result<AssetValue> Fail(string path, string reason) => Result<AssetValue>.Fail($"{path} {reason}");

    private static void AddInt(List<byte> output, long value, int width, bool big)
    {
        Span<byte> field = stackalloc byte[8];
        switch (width)
        {
            case 1: field[0] = (byte)value; break;
            case 2:
                if (big) BinaryPrimitives.WriteInt16BigEndian(field, (short)value);
                else BinaryPrimitives.WriteInt16LittleEndian(field, (short)value);
                break;
            case 4:
                if (big) BinaryPrimitives.WriteInt32BigEndian(field, (int)value);
                else BinaryPrimitives.WriteInt32LittleEndian(field, (int)value);
                break;
            default:
                if (big) BinaryPrimitives.WriteInt64BigEndian(field, value);
                else BinaryPrimitives.WriteInt64LittleEndian(field, value);
                break;
        }
        output.AddRange(field[..width].ToArray());
    }

    private static void Pad4(List<byte> output)
    {
        while (output.Count % 4 != 0) output.Add(0);
    }
}
