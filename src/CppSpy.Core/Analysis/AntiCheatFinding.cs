namespace CppSpy.Core.Analysis;

public enum AntiCheatSignal
{
    ProcessExit,

    SuspiciousFileCheck,

    AntiDebugCheck,

    RootDetection,

    EmulatorDetection,

    SpeedHackCheck,

    IntegrityCheck,

    OverlayDetection,

    DiscordAlert,

    TelegramAlert,
}

public sealed record AntiCheatFinding(int TypeDef, int MethodIndex, AntiCheatSignal Signal, string Detail);
