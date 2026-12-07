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

    public static AntiCheatScan Scan(Il2CppProgram program, MethodDecompiler decompiler, IReadOnlyList<int> typeDefs,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(program.Image, "anti-cheat scan");
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        var candidates = AntiCheatCandidates.Find(program, decompiler, options);
        var own = decompiler.Separate();
        var unread = new ConcurrentDictionary<int, bool>();
        own.BodyNotWritten = method => unread.TryAdd(method, true);
        using var writers = new ThreadLocal<CSharpWriter>(() => new CSharpWriter(program, new CSharpOptions
        {
            Annotations = false,
            ShowAccessorMethods = true,
            BodyWriter = (method, builder, sourceWriter) => candidates.Contains(method) && own.WriteBody(method, builder, sourceWriter),
        }));
        var results = new List<AntiCheatFinding>[typeDefs.Count];
        int done = 0;
        var running = new ConcurrentDictionary<int, bool>();
        using var ticker = new Timer(_ => progress?.Report(Status(program, done, typeDefs.Count, running.Keys)), null, 2000, 2000);
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, typeDefs.Count), EnumerablePartitionerOptions.NoBuffering), options, i =>
        {
            running.TryAdd(typeDefs[i], true);
            results[i] = ScanType(typeDefs[i], writers.Value!, own, method => { if (candidates.Contains(program.Methods[method])) unread.TryAdd(method, true); }, cancellationToken);
            running.TryRemove(typeDefs[i], out bool _);
            Interlocked.Increment(ref done);
        });
        var machineCode = unread.Keys.Order().ToList();
        progress?.Report($"Checking the machine code of {machineCode.Count:N0} method(s)...");
        var extra = new List<AntiCheatFinding>[machineCode.Count];
        Parallel.For(0, extra.Length, options, i => extra[i] = ScanEvidence(RootType(program, machineCode[i]), machineCode[i], candidates.Evidence(machineCode[i])));
        return new AntiCheatScan(results.Concat(extra).SelectMany(findings => findings).ToList(), machineCode);
    }

    private static int RootType(Il2CppProgram program, int method)
    {
        int type = program.Methods[method].TypeIndex;
        for (int guard = 0; guard < 32 && program.Types[type].DeclaringIndex >= 0; guard++) type = program.Types[type].DeclaringIndex;
        return type;
    }

    internal static List<AntiCheatFinding> ScanEvidence(int typeDef, int method, string evidence)
    {
        var findings = new List<AntiCheatFinding>();
        ScanText(typeDef, evidence, _ => method, findings);
        return findings.Select(finding => finding with { Detail = finding.Detail.TrimEnd('=', ' ') + " (found in machine code)" }).Distinct().ToList();
    }

    private static IEnumerable<int> MethodsIn(Il2CppProgram program, int typeDef) =>
        program.TypeMethods(typeDef).Where(method => method >= 0 && method < program.Methods.Length)
            .Concat(program.Types[typeDef].Nested.SelectMany(nested => MethodsIn(program, nested)));

    private static string Status(Il2CppProgram program, int done, int total, ICollection<int> running) =>
        $"Scanning for anti-cheat checks... {done:N0} / {total:N0}, working on {string.Join(", ", running.Take(2).Select(type => program.TypeName(type, full: false)))}";

    private static List<AntiCheatFinding> ScanType(int typeDef, CSharpWriter writer, MethodDecompiler decompiler, Action<int> notRead, CancellationToken cancellationToken)
    {
        var findings = new List<AntiCheatFinding>();
        decompiler.BeginDocument(TimeSpan.FromDays(1), maxBytes: int.MaxValue, cancellationToken);
        try { ScanDoc(typeDef, writer.WriteType(typeDef), findings); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            foreach (int method in MethodsIn(decompiler.Program, typeDef)) notRead(method);
        }
        finally { decompiler.EndDocument(); }
        return findings;
    }

    public static void ScanDoc(int typeDef, SourceDoc doc, List<AntiCheatFinding> findings) =>
        ScanText(typeDef, doc.Text, offset => MethodAt(doc, offset), findings);

    private static void ScanText(int typeDef, string text, Func<int, int> methodAt, List<AntiCheatFinding> findings)
    {
        foreach (Match match in ProcessExitPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(match.Index), AntiCheatSignal.ProcessExit, match.Value.TrimEnd('(').TrimEnd()));

        foreach (Match fileMatch in FileCheckPattern.Matches(text))
        {
            string arg = fileMatch.Groups[1].Value;
            if (SuspiciousKeywords.Any(k => arg.Contains(k, StringComparison.OrdinalIgnoreCase)))
                findings.Add(new AntiCheatFinding(typeDef, methodAt(fileMatch.Index), AntiCheatSignal.SuspiciousFileCheck, Truncate(fileMatch.Value)));
        }

        foreach (Match debugMatch in AntiDebugPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(debugMatch.Index), AntiCheatSignal.AntiDebugCheck, debugMatch.Value.TrimEnd('(').TrimEnd()));

        foreach (Match rootMatch in RootDetectionPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(rootMatch.Index), AntiCheatSignal.RootDetection, Truncate(rootMatch.Value)));

        foreach (Match emulatorMatch in EmulatorPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(emulatorMatch.Index), AntiCheatSignal.EmulatorDetection, emulatorMatch.Value.Trim('"')));

        foreach (Match speedMatch in SpeedHackPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(speedMatch.Index), AntiCheatSignal.SpeedHackCheck, speedMatch.Value.Trim()));

        foreach (Match integrityMatch in IntegrityPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(integrityMatch.Index), AntiCheatSignal.IntegrityCheck, integrityMatch.Value.TrimEnd('(').TrimEnd()));

        foreach (Match overlayMatch in OverlayPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(overlayMatch.Index), AntiCheatSignal.OverlayDetection, overlayMatch.Value));

        foreach (Match discordMatch in DiscordPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(discordMatch.Index), AntiCheatSignal.DiscordAlert, "Discord webhook referenced in this method"));

        foreach (Match telegramMatch in TelegramPattern.Matches(text))
            findings.Add(new AntiCheatFinding(typeDef, methodAt(telegramMatch.Index), AntiCheatSignal.TelegramAlert, "Telegram bot API referenced in this method"));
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
