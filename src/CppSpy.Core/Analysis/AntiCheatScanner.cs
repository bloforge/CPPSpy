using CppSpy.Core.Arch;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class AntiCheatScanner
{
    private static readonly string[] SuspiciousKeywords =
    {
        "mod", "melon", "lemon", "bepinex", "harmony", "xposed", "frida", "cheat", "hack", "inject", "patch", "tamper",
        "gameguardian", "cheatengine", "luckypatcher", "sbgamehacker", "creehack", "substrate", "zygisk", "riru", "xmodgames",
    };

    private static readonly Regex ProcessExitPattern = new(@"\b(?:Application\.Quit|Environment\.Exit)\s*\(", RegexOptions.Compiled);
    private static readonly Regex FileCheckPattern = new(@"\b(?:Directory|File)\.Exists\s*\(([^)]*)\)", RegexOptions.Compiled);
    private static readonly Regex DiscordPattern = new(@"discord(?:app)?\.com/api/webhooks", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex TelegramPattern = new(@"api\.telegram\.org/bot", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AntiDebugPattern =
        new(@"\b(?:Debugger\.IsAttached|IsDebuggerPresent|TracerPid)\b|\bptrace\s*\(", RegexOptions.Compiled);

    private static readonly Regex RootDetectionPattern = new(
        @"/system/(?:xbin|bin|sbin)/su\b|/su/bin/su\b|\bSuperuser\.apk\b|com\.noshufou\.android\.su\b|" +
        @"com\.koushikdutta\.superuser\b|eu\.chainfire\.supersu\b|com\.topjohnwu\.magisk\b|\bMagisk\b|\bRootBeer\b",
        RegexOptions.Compiled);

    private static readonly Regex EmulatorPattern = new(
        "\"(?:generic_x86|sdk_gphone|google_sdk|Genymotion|VirtualBox|goldfish|ranchu|BlueStacks|LDPlayer|MEmu|Nox(?:Player)?)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex SpeedHackPattern =
        new(@"\bTime\.(?:timeScale|captureFramerate)\s*(?:==|!=|<=|>=|<|>)", RegexOptions.Compiled);

    private static readonly Regex IntegrityPattern =
        new(@"\bGetPackageInfo\s*\(|\bGET_SIGNATURES\b|\bGET_SIGNING_CERTIFICATES\b", RegexOptions.Compiled);

    private static readonly Regex OverlayPattern =
        new(@"\bcanDrawOverlays\b|\bSYSTEM_ALERT_WINDOW\b|\bisAccessibilityServiceEnabled\b", RegexOptions.Compiled);

    public static List<AntiCheatFinding> Scan(Il2CppProgram program, MethodDecompiler decompiler, IReadOnlyList<int> typeDefs,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(program.Image, "anti-cheat scan");
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        var candidates = AntiCheatCandidates.Find(program, decompiler, options);
        using var writers = new ThreadLocal<CSharpWriter>(() => new CSharpWriter(program, new CSharpOptions
        {
            Annotations = false,
            ShowAccessorMethods = true,
            BodyWriter = (method, builder, sourceWriter) => candidates.Contains(method) && decompiler.WriteBody(method, builder, sourceWriter),
        }));
        var results = new List<AntiCheatFinding>[typeDefs.Count];
        int done = 0;
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, typeDefs.Count), EnumerablePartitionerOptions.NoBuffering), options, i =>
        {
            results[i] = ScanType(typeDefs[i], writers.Value!, decompiler);
            int count = Interlocked.Increment(ref done);
            if (count % 250 == 0) progress?.Report($"Scanning for anti-cheat checks... {count:N0} / {typeDefs.Count:N0}");
        });
        return results.SelectMany(findings => findings).ToList();
    }

    private static List<AntiCheatFinding> ScanType(int typeDef, CSharpWriter writer, MethodDecompiler decompiler)
    {
        var findings = new List<AntiCheatFinding>();
        decompiler.BeginDocument(TimeSpan.FromMinutes(1), maxBytes: 256 * 1024);
        try { ScanDoc(typeDef, writer.WriteType(typeDef), findings); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            return findings;
        }
        finally { decompiler.EndDocument(); }
        return findings;
    }

    public static void ScanDoc(int typeDef, SourceDoc doc, List<AntiCheatFinding> findings)
    {
        string text = doc.Text;

        foreach (Match match in ProcessExitPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, match.Index), AntiCheatSignal.ProcessExit, match.Value.TrimEnd('(').TrimEnd()));

        foreach (Match fileMatch in FileCheckPattern.Matches(text))
        {
            string arg = fileMatch.Groups[1].Value;
            if (SuspiciousKeywords.Any(k => arg.Contains(k, StringComparison.OrdinalIgnoreCase)))
                findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, fileMatch.Index), AntiCheatSignal.SuspiciousFileCheck, Truncate(fileMatch.Value)));
        }

        foreach (Match debugMatch in AntiDebugPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, debugMatch.Index), AntiCheatSignal.AntiDebugCheck, debugMatch.Value.TrimEnd('(').TrimEnd()));

        foreach (Match rootMatch in RootDetectionPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, rootMatch.Index), AntiCheatSignal.RootDetection, Truncate(rootMatch.Value)));

        foreach (Match emulatorMatch in EmulatorPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, emulatorMatch.Index), AntiCheatSignal.EmulatorDetection, emulatorMatch.Value.Trim('"')));

        foreach (Match speedMatch in SpeedHackPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, speedMatch.Index), AntiCheatSignal.SpeedHackCheck, speedMatch.Value.Trim()));

        foreach (Match integrityMatch in IntegrityPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, integrityMatch.Index), AntiCheatSignal.IntegrityCheck, integrityMatch.Value.TrimEnd('(').TrimEnd()));

        foreach (Match overlayMatch in OverlayPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, overlayMatch.Index), AntiCheatSignal.OverlayDetection, overlayMatch.Value));

        foreach (Match discordMatch in DiscordPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, discordMatch.Index), AntiCheatSignal.DiscordAlert, "Discord webhook referenced in this method"));

        foreach (Match telegramMatch in TelegramPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, MethodAt(doc, telegramMatch.Index), AntiCheatSignal.TelegramAlert, "Telegram bot API referenced in this method"));
    }

    private static int MethodAt(SourceDoc doc, int textOffset)
    {
        int best = -1, bestOffset = -1;
        foreach (var (methodIndex, offset) in doc.MethodAnchors)
            if (offset <= textOffset && offset > bestOffset) { bestOffset = offset; best = methodIndex; }
        return best;
    }

    private static string Truncate(string text) => text.Length > 140 ? text[..140] + "..." : text;
}
