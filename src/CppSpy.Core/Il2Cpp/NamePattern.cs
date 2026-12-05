using System.Text.RegularExpressions;

namespace CppSpy.Core.Il2Cpp;

public sealed class NamePattern
{
    private readonly Regex _regex;

    private NamePattern(Regex regex, bool qualified)
    {
        _regex = regex;
        Qualified = qualified;
    }

    public bool Qualified { get; }

    public static Result<NamePattern> Parse(string pattern)
    {
        pattern = pattern.Trim();
        if (pattern.Length == 0) return Result<NamePattern>.Fail("type a name or a pattern such as get_Is*Premium*");
        if (!pattern.Any(char.IsLetterOrDigit)) return Result<NamePattern>.Fail("the pattern needs at least one letter or digit");
        string expression = "^" + Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$";
        var regex = new Regex(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return Result<NamePattern>.Ok(new NamePattern(regex, pattern.Contains('.')));
    }

    public bool IsMatch(string text) => _regex.IsMatch(text);

    public bool IsMatch(string typeName, string methodName) => Qualified ? IsMatch($"{typeName}.{methodName}") : IsMatch(methodName);
}
