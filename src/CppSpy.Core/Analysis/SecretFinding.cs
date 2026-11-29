namespace CppSpy.Core.Analysis;

public enum SecretSeverity { Medium, High }

public sealed record SecretFinding(string Category, SecretSeverity Severity, object Tag);
