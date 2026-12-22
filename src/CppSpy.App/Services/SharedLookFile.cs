using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CppSpy.Core;

namespace CppSpy.App.Services;

public static class SharedLookFile
{
    public const string Filter = "CPPSpy settings (*.cppspylook)|*.cppspylook|All files|*.*";
    private const int MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static Result<bool> Write(string path, SharedLook look)
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(look, Json));
            return Result<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to write {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    public static Result<SharedLook> Read(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > MaxBytes) return Result<SharedLook>.Fail($"{name} is too large to be a settings file");
            return JsonSerializer.Deserialize<SharedLook>(File.ReadAllText(path)) is { Kind: SharedLook.FileKind } look
                ? Result<SharedLook>.Ok(look)
                : Result<SharedLook>.Fail($"{name} is not a cppspy settings file");
        }
        catch (JsonException)
        {
            return Result<SharedLook>.Fail($"{name} is not a cppspy settings file");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<SharedLook>.Fail($"failed to read {name}: {exception.Message}");
        }
    }
}
