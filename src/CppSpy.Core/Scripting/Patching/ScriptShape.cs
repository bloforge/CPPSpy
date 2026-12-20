using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptShape
{
    private static readonly string[] Save =
    [
        "sub sp, sp, #320",
        "stp x0, x1, [sp]",
        "stp x2, x3, [sp, #16]",
        "stp x4, x5, [sp, #32]",
        "stp x6, x7, [sp, #48]",
        "str x8, [sp, #192]",
        "stp q0, q1, [sp, #64]",
        "stp q2, q3, [sp, #96]",
        "stp q4, q5, [sp, #128]",
        "stp q6, q7, [sp, #160]",
        "stp x29, x30, [sp, #208]",
    ];

    private static readonly string[] Restore =
    [
        "ldp x0, x1, [sp]",
        "ldp x2, x3, [sp, #16]",
        "ldp x4, x5, [sp, #32]",
        "ldp x6, x7, [sp, #48]",
        "ldr x8, [sp, #192]",
        "ldp q0, q1, [sp, #64]",
        "ldp q2, q3, [sp, #96]",
        "ldp q4, q5, [sp, #128]",
        "ldp q6, q7, [sp, #160]",
    ];

    private static readonly string[] Leave =
    [
        "ldp x29, x30, [sp, #208]",
        "add sp, sp, #320",
    ];

    private static readonly string[] Keep =
    [
        "stp x0, x1, [sp, #224]",
        "str x8, [sp, #240]",
        "stp q0, q1, [sp, #256]",
        "stp q2, q3, [sp, #288]",
    ];

    private static readonly string[] Take =
    [
        "ldp x0, x1, [sp, #224]",
        "ldr x8, [sp, #240]",
        "ldp q0, q1, [sp, #256]",
        "ldp q2, q3, [sp, #288]",
    ];

    public static string? Wrapper(HookMode mode) => mode switch
    {
        HookMode.Prefix => Join(Save, ["bl {body}"], Restore, Leave, ["b {original}"]),
        HookMode.Postfix => Join(Save, ["bl {original}"], Keep, Restore, ["bl {body}"], Take, Leave, ["ret"]),
        _ => null,
    };

    public static string Fill(string text, ulong body, ulong original) =>
        text.Replace("{body}", $"0x{body:X}", StringComparison.Ordinal).Replace("{original}", $"0x{original:X}", StringComparison.Ordinal);

    private static string Join(params string[][] parts) => string.Join("\n", parts.SelectMany(part => part));
}
