namespace CppSpy.Core;

public static class ReleaseVersion
{
    public static bool IsOlder(string publishedTag, string runningVersion)
    {
        if (!TryParse(publishedTag, out var published) || !TryParse(runningVersion, out var running)) return false;
        return published < running;
    }

    private static bool TryParse(string text, out Version? version)
    {
        string digits = text.StartsWith('v') || text.StartsWith('V') ? text[1..] : text;
        return Version.TryParse(digits, out version);
    }
}
