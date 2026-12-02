using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static Expr See(Expr expression, int depth = 6)
    {
        if (depth <= 0) return expression;
        return ExprUtil.Map(expression, node =>
        {
            if (node is VarRef { Var.Def: Assign a } vr && !ReferenceEquals(a.Value, vr)) return See(a.Value, depth - 1);
            return node;
        });
    }

    public static void SetupParameters(LoweringContext context)
    {
        var function = context.Fn;
        if (context.IsNative) { SetupNativeParameters(context); return; }
        context.Args = context.Model.AssignArguments(context.Sig);
        var map = new Dictionary<Var, Expr>();

        for (int i = 0; i < context.Args.Count; i++)
        {
            var slot = context.Args[i];
            var type = context.Model.ToCs(slot.Type);
            var parameterVariable = new Var(RegClass.Int, -1000 - i, 0) { Name = slot.Name == "this" ? "this" : Sanitize(slot.Name), Type = type, Bits = type.IsFloating ? type.Bits : 64 };
            context.ParamVars.Add(parameterVariable);
            context.Types[parameterVariable] = type;

            switch (slot.Loc)
            {
                case IntRegLoc intLocation when function.EntryVars.TryGetValue((RegClass.Int, intLocation.Reg), out var intEntry):
                    map[intEntry] = new VarRef(parameterVariable);
                    break;
                case IndirectLoc indirectLocation when function.EntryVars.TryGetValue((RegClass.Int, indirectLocation.Reg), out var indirectEntry):
                    map[indirectEntry] = new VarRef(parameterVariable);
                    break;
                case IntPairLoc pair:
                    for (int k = 0; k < pair.Count; k++)
                        if (function.EntryVars.TryGetValue((RegClass.Int, pair.FirstReg + k), out var pairEntry)) map[pairEntry] = new StructPart(new VarRef(parameterVariable), k, false);
                    break;
                case FloatRegLoc floatLocation when function.EntryVars.TryGetValue((RegClass.Float, floatLocation.Reg), out var floatEntry):
                    map[floatEntry] = new VarRef(parameterVariable);
                    break;
                case HfaLoc h:
                    for (int k = 0; k < h.Count; k++)
                        if (function.EntryVars.TryGetValue((RegClass.Float, h.FirstReg + k), out var floatPairEntry)) map[floatPairEntry] = new StructPart(new VarRef(parameterVariable), k, h.IsDouble);
                    break;
                case StackLoc stackLocation when function.EntryVars.TryGetValue((RegClass.Stack, stackLocation.Offset), out var stackEntry):
                    map[stackEntry] = new VarRef(parameterVariable);
                    break;
            }
        }

        foreach (var (key, entry) in function.EntryVars)
        {
            if (map.ContainsKey(entry)) continue;
            if (key.Item1 == RegClass.Flags) continue;
            map[entry] = new Undef();
        }
        if (map.Count == 0) return;

        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef vr && map.TryGetValue(vr.Var, out var rep) ? rep : n);
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts) statement.MapExprs(Apply);
            foreach (var phi in block.Phis)
                foreach (var predecessor in phi.Inputs.Keys.ToList()) phi.Inputs[predecessor] = Apply(phi.Inputs[predecessor]);
        }
    }

    private static void SetupNativeParameters(LoweringContext context)
    {
        var function = context.Fn;
        var map = new Dictionary<Var, Expr>();
        int index = 0;
        foreach (var ((cls, reg), entry) in function.EntryVars.OrderBy(kv => kv.Key.Item1).ThenBy(kv => kv.Key.Item2))
        {
            if (cls == RegClass.Int && reg is >= 0 and < 8 || cls == RegClass.Float && reg is >= 0 and < 8)
            {
                var parameterVariable = new Var(cls, -1000 - index++, 0)
                {
                    Name = cls == RegClass.Float ? $"f{reg}" : $"a{reg}",
                    Type = CsType.Unknown,
                    Bits = cls == RegClass.Float ? 32 : 64,
                };
                context.ParamVars.Add(parameterVariable);
                context.Types[parameterVariable] = CsType.Unknown;
                map[entry] = new VarRef(parameterVariable);
            }
            else if (cls != RegClass.Flags) map[entry] = new Undef();
        }
        if (map.Count == 0) return;
        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef vr && map.TryGetValue(vr.Var, out var rep) ? rep : n);
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts) statement.MapExprs(Apply);
            foreach (var phi in block.Phis)
                foreach (var predecessor in phi.Inputs.Keys.ToList()) phi.Inputs[predecessor] = Apply(phi.Inputs[predecessor]);
        }
    }

    public static string Sanitize(string name)
    {
        if (name.Length == 0) return "_";
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
        string s = new string(chars);
        if (char.IsDigit(s[0])) s = "_" + s;
        return CSharpKeywords.Contains(s) ? "@" + s : s;
    }

    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal",
        "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float",
        "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new",
        "null", "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return",
        "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try",
        "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    public static void LowerReturns(LoweringContext context)
    {
        if (context.IsNative)
        {
            foreach (var block in context.Fn.Blocks)
            {
                if (block.Term is not Return nativeReturn) continue;
                nativeReturn.Value = nativeReturn.RegValues.Count > 0 && nativeReturn.RegValues[0] is not Undef ? nativeReturn.RegValues[0] : null;
                nativeReturn.RegValues = new List<Expr>();
            }
            return;
        }
        var signature = context.Sig;
        var kind = context.Model.Classify(signature.Return, out _, out var layout);
        foreach (var returnBlock in context.Fn.Blocks)
        {
            if (returnBlock.Term is not Return returnStatement) continue;
            var registerValues = returnStatement.RegValues;
            Expr? value = null;
            switch (kind)
            {
                case Il2CppModel.PassKind.Void: break;
                case Il2CppModel.PassKind.Int: value = registerValues.Count > 0 ? registerValues[0] : null; break;
                case Il2CppModel.PassKind.Float: value = registerValues.Count > 2 ? Scalar32(registerValues[2]) : null; break;
                case Il2CppModel.PassKind.Double: value = registerValues.Count > 2 ? registerValues[2] : null; break;
                case Il2CppModel.PassKind.Hfa:
                    {
                        var parts = new List<Expr>();
                        for (int i = 0; i < layout!.HfaCount && 2 + i < registerValues.Count; i++) parts.Add(layout.HfaDouble ? registerValues[2 + i] : Scalar32(registerValues[2 + i]));
                        value = new MakeStruct(context.Model.ToCs(signature.Return), parts);
                        break;
                    }
                case Il2CppModel.PassKind.SmallStruct:
                    value = new MakeStruct(context.Model.ToCs(signature.Return), registerValues.Take(2).ToList());
                    break;
                default: break;
            }
            returnStatement.Value = value;
            returnStatement.RegValues = new List<Expr>();
        }
    }
}
