namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static bool NarrowIndexVars(LoweringContext context)
    {
        var candidates = context.Types.Where(entry => entry.Value == CsType.Int64 && (entry.Key.Def is Assign || entry.Key.PhiDef is not null)).Select(entry => entry.Key).ToHashSet();
        if (candidates.Count == 0) return false;

        var allowed = new HashSet<Expr>(ReferenceEqualityComparer.Instance);
        var anchors = new HashSet<Var>();
        var links = new List<(Var Target, Var Source)>();
        var blocked = new HashSet<Var>();
        var roots = context.Fn.Blocks.SelectMany(block => block.Phis.SelectMany(phi => phi.Inputs.Values).Concat(block.Stmts.SelectMany(statement => statement.Operands()))).ToList();

        foreach (var root in roots)
            ExprUtil.Visit(root, node => NoteBoundUse(node, allowed, anchors));
        foreach (var block in context.Fn.Blocks)
        {
            foreach (var phi in block.Phis) NotePhi(phi, allowed, links, blocked);
            foreach (var statement in block.Stmts)
            {
                if (statement is Assign assign) NoteAssign(assign, allowed, links, blocked);
                else foreach (var definition in statement.Defs()) blocked.Add(definition);
            }
        }
        foreach (var root in roots)
            ExprUtil.Visit(root, node => { if (node is VarRef reference && !allowed.Contains(reference)) blocked.Add(reference.Var); });

        bool Narrowable(Var variable) => candidates.Contains(variable) && !blocked.Contains(variable);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var (target, source) in links)
            {
                if (!Narrowable(source) && Narrowable(target)) { blocked.Add(target); changed = true; }
                if (!Narrowable(target) && Narrowable(source)) { blocked.Add(source); changed = true; }
            }
        }

        var reached = new HashSet<Var>(candidates.Where(variable => Narrowable(variable) && anchors.Contains(variable)));
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var (target, source) in links)
            {
                if (reached.Contains(target) && Narrowable(source) && reached.Add(source)) grew = true;
                if (reached.Contains(source) && Narrowable(target) && reached.Add(target)) grew = true;
            }
        }

        foreach (var variable in reached) context.Types[variable] = CsType.Int32;
        return reached.Count > 0;
    }

    private static void NoteBoundUse(Expr node, HashSet<Expr> allowed, HashSet<Var> anchors)
    {
        switch (node)
        {
            case ArrayElem { Index: VarRef index }:
                allowed.Add(index);
                anchors.Add(index.Var);
                break;
            case Trunc { Width: 32, A: VarRef truncated }:
                allowed.Add(truncated);
                break;
            case Cvt { Kind: CvtKind.SIntToFloat, A: VarRef converted }:
                allowed.Add(converted);
                break;
            case Cmp { IsFloat: false, Cc: Cc.Eq or Cc.Ne or Cc.Lt or Cc.Ge or Cc.Gt or Cc.Le } compare:
                NoteComparedVar(compare.A, compare.B, allowed, anchors);
                NoteComparedVar(compare.B, compare.A, allowed, anchors);
                break;
        }
    }

    private static void NoteComparedVar(Expr variable, Expr bound, HashSet<Expr> allowed, HashSet<Var> anchors)
    {
        if (variable is not VarRef reference) return;
        if (bound is ArrayLength or StringLength)
        {
            allowed.Add(reference);
            anchors.Add(reference.Var);
        }
        else if (bound is Const constant && FitsInt(constant.Value)) allowed.Add(reference);
    }

    private static void NotePhi(PhiNode phi, HashSet<Expr> allowed, List<(Var Target, Var Source)> links, HashSet<Var> blocked)
    {
        foreach (var input in phi.Inputs.Values)
        {
            switch (input)
            {
                case VarRef reference:
                    allowed.Add(reference);
                    links.Add((phi.Dst, reference.Var));
                    break;
                case Const constant when FitsInt(constant.Value): break;
                case Undef: break;
                default: blocked.Add(phi.Dst); break;
            }
        }
    }

    private static void NoteAssign(Assign assign, HashSet<Expr> allowed, List<(Var Target, Var Source)> links, HashSet<Var> blocked)
    {
        switch (assign.Value)
        {
            case Const constant when !FitsInt(constant.Value): blocked.Add(assign.Dst); break;
            case Const: break;
            case VarRef reference:
                allowed.Add(reference);
                links.Add((assign.Dst, reference.Var));
                break;
            case Bin { Op: BinOp.Add or BinOp.Sub, A: VarRef reference, B: Const step }:
                allowed.Add(reference);
                links.Add((assign.Dst, reference.Var));
                if (!FitsInt(step.Value)) blocked.Add(assign.Dst);
                break;
            default: blocked.Add(assign.Dst); break;
        }
    }

    private static bool FitsInt(long value) => value >= int.MinValue && value <= int.MaxValue;
}
