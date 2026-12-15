using System.Globalization;
using System.Text;
using System.Text.Json;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class FridaTraceScript
{
    public const int HookLimit = 2000;

    private sealed record Hook(ulong Rva, string Name, bool Instance, IReadOnlyList<(string Name, string Kind)> Parameters, string Return);

    public static List<MethodInfo> Select(Il2CppProgram program, NamePattern pattern, CancellationToken cancellationToken = default)
    {
        var matches = new List<MethodInfo>();
        var typeMatches = new Dictionary<int, bool>();
        foreach (var method in program.Methods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (method is null || method.Address == 0) continue;
            if (!typeMatches.TryGetValue(method.TypeIndex, out bool match))
            {
                match = pattern.IsMatch(program.TypeName(method.TypeIndex)) || pattern.IsMatch(program.Types[method.TypeIndex].Namespace);
                typeMatches[method.TypeIndex] = match;
            }
            if (match) matches.Add(method);
        }
        return matches;
    }

    public static string Build(Il2CppProgram program, IReadOnlyList<MethodInfo> methods, CancellationToken cancellationToken = default)
    {
        ulong moduleBase = ModuleBase(program.Image);
        var constants = new Constants(program);
        var hooks = new List<Hook>();
        var seen = new HashSet<ulong>();
        int withCode = 0;
        foreach (var method in methods.Where(method => method.Address != 0).OrderBy(method => method.Address))
        {
            cancellationToken.ThrowIfCancellationRequested();
            withCode++;
            if (hooks.Count >= HookLimit || !seen.Add(method.Address)) continue;
            hooks.Add(MakeHook(program, constants, method, method.Address - moduleBase));
        }

        string moduleName = program.Image.SoName ?? Path.GetFileName(program.Image.Path.Split("!/")[^1]);
        var builder = new StringBuilder();
        builder.Append("// cppspy trace script for ").Append(moduleName).Append('\n');
        builder.Append("// hooks ").Append(hooks.Count.ToString(CultureInfo.InvariantCulture)).Append(" of ").Append(withCode.ToString(CultureInfo.InvariantCulture))
            .Append(" selected methods with code, capped at ").Append(HookLimit.ToString(CultureInfo.InvariantCulture)).Append('\n');
        builder.Append("// methods that share code are hooked once, and argument decoding assumes arm64\n\n");
        builder.Append("const moduleName = ").Append(JsonSerializer.Serialize(moduleName)).Append(";\n");
        builder.Append("const hooks = [\n");
        foreach (var hook in hooks)
        {
            builder.Append("  [0x").Append(hook.Rva.ToString("X", CultureInfo.InvariantCulture)).Append(", ").Append(JsonSerializer.Serialize(hook.Name))
                .Append(", ").Append(hook.Instance ? "true" : "false").Append(", [");
            builder.Append(string.Join(", ", hook.Parameters.Select(parameter => $"[{JsonSerializer.Serialize(parameter.Name)}, \"{parameter.Kind}\"]")));
            builder.Append("], \"").Append(hook.Return).Append("\"],\n");
        }
        builder.Append("];\n\n");
        builder.Append(Runtime.Replace("\r\n", "\n", StringComparison.Ordinal));
        return builder.ToString();
    }

    private static ulong ModuleBase(BinaryImage image)
    {
        var loads = image.Segments.Where(segment => segment.Type == "LOAD").ToList();
        return loads.Count == 0 ? image.BaseAddr : loads.Min(segment => segment.Addr & ~0xFFFUL);
    }

    private static Hook MakeHook(Il2CppProgram program, Constants constants, MethodInfo method, ulong rva)
    {
        var parameters = new List<(string Name, string Kind)>();
        for (int i = 0; i < method.Def.ParameterCount; i++)
        {
            int parameterIndex = method.Def.ParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= program.Meta.Parameters.Length) break;
            var type = program.TypeTable.Get(program.Meta.Parameters[parameterIndex].TypeIndex);
            parameters.Add((program.Names.Param(parameterIndex, i), Kind(program, constants, type)));
        }
        string name = program.TypeName(method.TypeIndex) + "." + program.Names.Method(method.Index);
        return new Hook(rva, name, !method.IsStatic, parameters, Kind(program, constants, program.TypeTable.Get(method.Def.ReturnType)));
    }

    private static string Kind(Il2CppProgram program, Constants constants, TypeRef type)
    {
        if (type.ByRef) return "ptr";
        byte code = type.Code;
        if (code == Et.ValueType && type.TypeDef >= 0 && type.TypeDef < program.Meta.Types.Length && program.Meta.Types[type.TypeDef].IsEnum)
            code = constants.UnderlyingCode(type.TypeDef);
        return code switch
        {
            Et.Void => "void",
            Et.Boolean => "bool",
            Et.Char => "char",
            Et.I1 => "i8",
            Et.U1 => "u8",
            Et.I2 => "i16",
            Et.U2 => "u16",
            Et.I4 => "i32",
            Et.U4 => "u32",
            Et.I8 => "i64",
            Et.U8 => "u64",
            Et.R4 => "f32",
            Et.R8 => "f64",
            Et.String => "str",
            Et.ValueType or Et.TypedByRef => "struct",
            Et.GenericInst when type.IsValueType => "struct",
            _ => "ptr",
        };
    }

    private const string Runtime = """
        const stringOffset = Process.pointerSize === 8 ? 0x10 : 0x8;
        const depths = new Map();

        function readString(pointer) {
          if (pointer.isNull()) return "null";
          const length = pointer.add(stringOffset).readS32();
          if (length < 0 || length > 4096) return "<string of " + length + " chars>";
          return JSON.stringify(pointer.add(stringOffset + 4).readUtf16String(length));
        }

        function signed64(value) {
          return value.compare(ptr("0x8000000000000000")) >= 0 ? "-" + ptr(0).sub(value).toString(10) : value.toString(10);
        }

        function format(kind, value, context, floatIndex) {
          switch (kind) {
            case "bool": return (value.toInt32() & 0xff) !== 0 ? "true" : "false";
            case "char": return JSON.stringify(String.fromCharCode(value.toInt32() & 0xffff));
            case "i8": return String((value.toInt32() << 24) >> 24);
            case "u8": return String(value.toInt32() & 0xff);
            case "i16": return String((value.toInt32() << 16) >> 16);
            case "u16": return String(value.toInt32() & 0xffff);
            case "i32": return String(value.toInt32());
            case "u32": return String(value.toUInt32());
            case "i64": return signed64(value);
            case "u64": return value.toString(10);
            case "f32": return String(context["s" + floatIndex]);
            case "f64": return String(context["d" + floatIndex]);
            case "str": return readString(value);
            case "struct": return "<struct>";
            default: return value.toString();
          }
        }

        function describe(args, context, instance, parameters) {
          const parts = [];
          let intIndex = 0;
          let floatIndex = 0;
          let lost = false;
          if (instance) parts.push("this=" + args[intIndex++]);
          for (const [name, kind] of parameters) {
            if (lost) { parts.push(name + "=?"); continue; }
            if (kind === "struct") { parts.push(name + "=<struct>"); lost = true; continue; }
            const isFloat = kind === "f32" || kind === "f64";
            if (isFloat && floatIndex >= 8) { parts.push(name + "=?"); continue; }
            const value = isFloat ? null : args[intIndex++];
            parts.push(name + "=" + format(kind, value, context, isFloat ? floatIndex++ : 0));
          }
          return parts.join(", ");
        }

        function attach(module) {
          for (const [rva, name, instance, parameters, returns] of hooks) {
            try {
              Interceptor.attach(module.base.add(rva), {
                onEnter(args) {
                  const depth = depths.get(this.threadId) || 0;
                  this.depth = depth;
                  depths.set(this.threadId, depth + 1);
                  console.log("[" + this.threadId + "] " + "  ".repeat(depth) + "-> " + name + "(" + describe(args, this.context, instance, parameters) + ")");
                },
                onLeave(retval) {
                  depths.set(this.threadId, this.depth);
                  const value = returns === "void" ? "" : " = " + format(returns, retval, this.context, 0);
                  console.log("[" + this.threadId + "] " + "  ".repeat(this.depth) + "<- " + name + value);
                }
              });
            } catch (error) {
              console.log("[cppspy] cannot hook " + name + ": " + error.message);
            }
          }
          console.log("[cppspy] tracing " + hooks.length + " method(s) in " + moduleName);
        }

        function start() {
          const module = Process.findModuleByName(moduleName);
          if (module === null) return false;
          attach(module);
          return true;
        }

        if (!start()) {
          const timer = setInterval(() => { if (start()) clearInterval(timer); }, 100);
        }

        """;
}
