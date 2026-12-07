namespace CppSpy.Core.Il2Cpp;

internal static class ModuleFileName
{
    private const string Fallback = "module.dll";

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Pick(string imageName, ISet<string> used)
    {
        string name = Sanitize(imageName);
        if (used.Add(name)) return name;
        string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
        for (int suffix = 2; ; suffix++)
        {
            string candidate = $"{stem}_{suffix}{extension}";
            if (used.Add(candidate)) return candidate;
        }
    }

    private static string Sanitize(string imageName)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string name = new string(imageName.Select(character => character is '/' or '\\' or ':' || invalid.Contains(character) ? '_' : character).ToArray())
            .Trim().TrimEnd('.', ' ');
        if (name.Length == 0) return Fallback;
        return DeviceNames.Contains(name.Split('.')[0]) ? "_" + name : name;
    }
}
