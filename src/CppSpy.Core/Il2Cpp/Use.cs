namespace CppSpy.Core.Il2Cpp;

public enum UseKind { Call, Reference, Read, Write }

public sealed record Use(ulong Site, ulong Function, UseKind Kind);
