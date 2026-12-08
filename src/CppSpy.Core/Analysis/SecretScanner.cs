using System.Text.RegularExpressions;
using CppSpy.Core.Explorer;

namespace CppSpy.Core.Analysis;

public static class SecretScanner
{
    private static readonly (string Category, SecretSeverity Severity, Regex Pattern)[] Rules =
    {
        ("Discord webhook", SecretSeverity.High,
            new Regex(@"https?://(?:canary\.|ptb\.)?discord(?:app)?\.com/api/webhooks/\d+/[\w-]+", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("Slack webhook", SecretSeverity.High,
            new Regex(@"https://hooks\.slack\.com/services/[\w/]+", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
        ("Slack token", SecretSeverity.High, new Regex(@"\bxox[baprs]-[0-9A-Za-z-]{10,}\b", RegexOptions.Compiled)),
        ("AWS access key", SecretSeverity.High, new Regex(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled)),
        ("Google/Firebase API key", SecretSeverity.High, new Regex(@"\bAIza[0-9A-Za-z_-]{35}\b", RegexOptions.Compiled)),
        ("Stripe key", SecretSeverity.High, new Regex(@"\b[sp]k_(live|test)_[0-9A-Za-z]{10,}\b", RegexOptions.Compiled)),
        ("Private key", SecretSeverity.High, new Regex(@"-----BEGIN (RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----", RegexOptions.Compiled)),
        ("JSON Web Token", SecretSeverity.Medium,
            new Regex(@"\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b", RegexOptions.Compiled)),
        ("Webhook-looking URL", SecretSeverity.Medium,
            new Regex("https?://[^\\s\"']*webhook[^\\s\"']*", RegexOptions.Compiled | RegexOptions.IgnoreCase)),
    };

    public static string? CategoryOf(string text)
    {
        if (text.Length < 8) return null;
        foreach (var (category, _, pattern) in Rules)
            if (pattern.IsMatch(text)) return category;
        return null;
    }

    public static List<SecretFinding> Scan(BinaryImage image)
    {
        var findings = new List<SecretFinding>();
        if (image.Il2Cpp is { } program)
        {
            int count = program.Meta.StringLiterals.Length;
            for (int i = 0; i < count; i++) Match(program.Meta.GetStringLiteral(i), new LiteralTag(i), findings);
        }
        foreach (var detectedString in image.Strings) Match(detectedString.Text, detectedString, findings);
        return findings;
    }

    private static void Match(string text, object tag, List<SecretFinding> findings)
    {
        if (text.Length < 8) return;
        foreach (var (category, severity, pattern) in Rules)
        {
            if (!pattern.IsMatch(text)) continue;
            findings.Add(new SecretFinding(category, severity, tag));
            return;
        }
    }
}
