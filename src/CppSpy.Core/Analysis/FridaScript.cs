using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CppSpy.Core.Analysis;

public static class FridaScript
{
    public static string Build(string moduleName, IReadOnlyList<(string Name, string Kind, IReadOnlyList<(ulong Rva, byte[] Bytes)> Patches)> hooks, IReadOnlyList<(string Name, string Reason)>? skipped = null)
    {
        var builder = new StringBuilder();
        builder.Append("const moduleName = ").Append(JsonSerializer.Serialize(moduleName)).Append(";\n");
        builder.Append("const skipped = [\n");
        foreach (var (name, reason) in skipped ?? Array.Empty<(string Name, string Reason)>())
            builder.Append("  { name: ").Append(JsonSerializer.Serialize(name)).Append(", reason: ").Append(JsonSerializer.Serialize(reason)).Append(" },\n");
        builder.Append("];\n");
        builder.Append("const hooks = [\n");
        foreach (var (name, kind, patches) in hooks)
        {
            builder.Append("  { name: ").Append(JsonSerializer.Serialize(name)).Append(", kind: ").Append(JsonSerializer.Serialize(kind)).Append(", patches: [");
            builder.Append(string.Join(", ", patches.Select(patch =>
                $"[0x{patch.Rva.ToString("X", CultureInfo.InvariantCulture)}, [{string.Join(", ", patch.Bytes.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture)))}]]")));
            builder.Append("] },\n");
        }
        builder.Append("];\n\n");
        builder.Append("""
            function apply() {
              const module = Process.findModuleByName(moduleName);
              if (module === null) return false;
              for (const item of skipped) console.log("[cppspy] not applied: " + item.name + " (" + item.reason + ")");
              for (const hook of hooks) {
                for (const [rva, bytes] of hook.patches) {
                  Memory.patchCode(module.base.add(rva), bytes.length, code => code.writeByteArray(bytes));
                }
                console.log("[cppspy] " + hook.kind + ": " + hook.name);
              }
              return true;
            }

            if (!apply()) {
              const timer = setInterval(() => { if (apply()) clearInterval(timer); }, 100);
            }

            """.Replace("\r\n", "\n", StringComparison.Ordinal));
        return builder.ToString();
    }
}
