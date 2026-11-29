namespace CppSpy.Core;

public static class PathDisplay
{
    private static readonly string? HomeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } homePath ? homePath.TrimEnd('\\', '/') : null;

    public static string Mask(string? path)
    {
        if (string.IsNullOrEmpty(path) || HomeDir is null) return path ?? "";
        if (path.Length > HomeDir.Length && path.StartsWith(HomeDir, StringComparison.OrdinalIgnoreCase) && (path[HomeDir.Length] == '\\' || path[HomeDir.Length] == '/'))
            return "~" + path[HomeDir.Length..];
        return string.Equals(path, HomeDir, StringComparison.OrdinalIgnoreCase) ? "~" : path;
    }

    public static string Expand(string? displayPath)
    {
        if (string.IsNullOrEmpty(displayPath) || HomeDir is null) return displayPath ?? "";
        if (displayPath == "~") return HomeDir;
        if (displayPath.Length > 1 && displayPath[0] == '~' && (displayPath[1] == '\\' || displayPath[1] == '/'))
            return HomeDir + displayPath[1..];
        return displayPath;
    }
}
