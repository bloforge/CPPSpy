namespace CppSpy.Core.Decompiler;

public static class Ssa
{
    public static void Build(IrFunction function, Cfg controlFlowGraph)
    {
        var defBlocks = new Dictionary<Var, HashSet<Block>>();
        var global = new HashSet<Var>();
        foreach (var orderedBlock in controlFlowGraph.Rpo)
        {
            var killed = new HashSet<Var>();
            foreach (var statement in orderedBlock.Stmts)
            {
                foreach (var operand in statement.Operands())
                    ExprUtil.Visit(operand, node => { if (node is VarRef variableReference && variableReference.Var.IsArch && !killed.Contains(variableReference.Var)) global.Add(variableReference.Var); });
                foreach (var definedVar in statement.Defs())
                {
                    killed.Add(definedVar);
                    if (!defBlocks.TryGetValue(definedVar, out var set)) defBlocks[definedVar] = set = new HashSet<Block>();
                    set.Add(orderedBlock);
                }
            }
        }

        var phiAt = new Dictionary<Block, Dictionary<Var, PhiNode>>();
        foreach (var (variable, blocks) in defBlocks)
        {
            if (!global.Contains(variable)) continue;
            var work = new Stack<Block>(blocks);
            var hasPhi = new HashSet<Block>();
            var queued = new HashSet<Block>(blocks);
            while (work.Count > 0)
            {
                DecompileBudget.Check();
                var workBlock = work.Pop();
                foreach (var frontierBlock in controlFlowGraph.Frontier[workBlock])
                {
                    if (!hasPhi.Add(frontierBlock)) continue;
                    var phi = new PhiNode(new Var(variable.Class, variable.Reg, 0) { Bits = variable.Bits }, variable);
                    frontierBlock.Phis.Add(phi);
                    if (!phiAt.TryGetValue(frontierBlock, out var map)) phiAt[frontierBlock] = map = new Dictionary<Var, PhiNode>();
                    map[variable] = phi;
                    if (queued.Add(frontierBlock)) work.Push(frontierBlock);
                }
            }
        }

        var stacks = new Dictionary<Var, Stack<Var>>();
        var versions = new Dictionary<Var, int>();
        function.EntryVars.Clear();

        Var NewVersion(Var architecture)
        {
            int nextVersion = versions.GetValueOrDefault(architecture) + 1;
            versions[architecture] = nextVersion;
            return new Var(architecture.Class, architecture.Reg, nextVersion) { Bits = architecture.Bits };
        }

        Var Current(Var currentArchitecture)
        {
            if (stacks.TryGetValue(currentArchitecture, out var stack) && stack.Count > 0) return stack.Peek();

            if (!function.EntryVars.TryGetValue((currentArchitecture.Class, currentArchitecture.Reg), out var entry))
            {
                entry = new Var(currentArchitecture.Class, currentArchitecture.Reg, 0) { Bits = currentArchitecture.Bits };
                function.EntryVars[(currentArchitecture.Class, currentArchitecture.Reg)] = entry;
            }
            return entry;
        }

        void Push(Var pushArchitecture, Var version)
        {
            if (!stacks.TryGetValue(pushArchitecture, out var pushStack)) stacks[pushArchitecture] = pushStack = new Stack<Var>();
            pushStack.Push(version);
        }

        Expr Rewrite(Expr expression) => ExprUtil.Map(expression, n => n is VarRef rewriteReference && rewriteReference.Var.IsArch ? new VarRef(Current(rewriteReference.Var)) : n);

        var iter = new Stack<(Block B, int Child, List<Var> Pushed)>();
        void Enter(Block enterBlock, List<Var> pushed)
        {
            foreach (var phi in enterBlock.Phis)
            {
                var phiVersion = NewVersion(phi.Arch);
                phiVersion.PhiDef = phi;
                phi.Dst = phiVersion;
                Push(phi.Arch, phiVersion);
                pushed.Add(phi.Arch);
            }
            foreach (var enterStatement in enterBlock.Stmts)
            {
                enterStatement.MapExprs(Rewrite);
                switch (enterStatement)
                {
                    case Assign assign:
                        {
                            var assignedVar = assign.Dst;
                            var assignVersion = NewVersion(assignedVar);
                            assignVersion.Def = assign;
                            assign.Dst = assignVersion;
                            Push(assignedVar, assignVersion);
                            pushed.Add(assignedVar);
                            break;
                        }
                    case CallStmt callStatement:
                        for (int i = 0; i < callStatement.Outputs.Count; i++)
                        {
                            var outputVar = callStatement.Outputs[i];
                            var callVersion = NewVersion(outputVar);
                            callVersion.Def = callStatement;
                            callStatement.Outputs[i] = callVersion;
                            Push(outputVar, callVersion);
                            pushed.Add(outputVar);
                        }
                        break;
                    case AsmStmt asmStatement:
                        for (int i = 0; i < asmStatement.Writes.Count; i++)
                        {
                            var writtenVar = asmStatement.Writes[i];
                            var asmVersion = NewVersion(writtenVar);
                            asmVersion.Def = asmStatement;
                            asmStatement.Writes[i] = asmVersion;
                            Push(writtenVar, asmVersion);
                            pushed.Add(writtenVar);
                        }
                        break;
                }
            }
            foreach (var successor in enterBlock.Succs)
            {
                foreach (var phi in successor.Phis)
                    phi.Inputs[enterBlock] = new VarRef(Current(phi.Arch));
            }
        }

        var rootPushed = new List<Var>();
        Enter(function.Entry, rootPushed);
        iter.Push((function.Entry, 0, rootPushed));
        while (iter.Count > 0)
        {
            DecompileBudget.Check();
            var (block, child, pushed) = iter.Pop();
            var kids = controlFlowGraph.DomChildren[block];
            if (child < kids.Count)
            {
                iter.Push((block, child + 1, pushed));
                var childBlock = kids[child];
                var childPushed = new List<Var>();
                Enter(childBlock, childPushed);
                iter.Push((childBlock, 0, childPushed));
            }
            else
            {
                foreach (var pushedVar in pushed) stacks[pushedVar].Pop();
            }
        }

        foreach (var functionBlock in function.Blocks) foreach (var blockStatement in functionBlock.Stmts) blockStatement.Block = functionBlock;
    }
}
