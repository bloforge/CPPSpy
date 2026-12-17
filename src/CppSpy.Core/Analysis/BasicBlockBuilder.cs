using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class BasicBlockBuilder
{
    public static IReadOnlyList<BasicBlock> Build(Function function)
    {
        function.BasicBlocks.Clear();
        var instructions = function.Instructions;
        if (instructions.Count == 0) return function.BasicBlocks;

        var words = instructions.Select(WordOf).ToArray();
        var leaders = new HashSet<ulong> { instructions[0].Addr };
        for (int i = 0; i < instructions.Count; i++)
        {
            uint word = words[i];
            if (A64.BranchTarget(instructions[i].Addr, word) is { } jumpTarget && !A64.IsBl(word) && function.Contains(jumpTarget)) leaders.Add(jumpTarget);
            if (EndsBlock(word) && i + 1 < instructions.Count) leaders.Add(instructions[i + 1].Addr);
            if (function.JumpTables.TryGetValue(instructions[i].Addr, out var cases)) leaders.UnionWith(cases);
        }

        var pending = new List<(int Start, int Last, List<BlockEdge> Edges)>();
        int start = 0;
        for (int i = 0; i < instructions.Count; i++)
        {
            bool blockEnds = i + 1 == instructions.Count || leaders.Contains(instructions[i + 1].Addr);
            if (!blockEnds) continue;

            var edges = new List<BlockEdge>();
            uint word = words[i];
            ulong programCounter = instructions[i].Addr, next = programCounter + 4;
            bool hasNext = i + 1 < instructions.Count;
            var target = A64.BranchTarget(programCounter, word);

            if (A64.IsB(word))
            {
                if (target is { } edgeTarget && function.Contains(edgeTarget)) edges.Add(new BlockEdge(edgeTarget, EdgeKind.Unconditional));
            }
            else if (A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word))
            {
                if (target is { } conditionalTarget && function.Contains(conditionalTarget)) edges.Add(new BlockEdge(conditionalTarget, EdgeKind.ConditionalTrue));
                if (hasNext) edges.Add(new BlockEdge(next, EdgeKind.ConditionalFalse));
            }
            else if (function.JumpTables.TryGetValue(programCounter, out var cases))
            {
                foreach (ulong caseTarget in cases.Distinct()) edges.Add(new BlockEdge(caseTarget, EdgeKind.Indirect));
            }
            else if (!A64.IsRet(word) && !A64.IsBr(word) && hasNext)
            {
                edges.Add(new BlockEdge(next, EdgeKind.Fallthrough));
            }
            pending.Add((start, i, edges));
            start = i + 1;
        }

        var reached = new HashSet<ulong> { instructions[0].Addr };
        foreach (var piece in pending)
            foreach (var edge in piece.Edges) reached.Add(edge.Target);
        int lastDispatch = -1;
        for (int blockIndex = 0; blockIndex < pending.Count; blockIndex++)
        {
            ulong blockStart = instructions[pending[blockIndex].Start].Addr;
            if (!reached.Contains(blockStart) && lastDispatch >= 0)
                pending[lastDispatch].Edges.Add(new BlockEdge(blockStart, EdgeKind.Indirect));
            int last = pending[blockIndex].Last;
            if (A64.IsBr(words[last])) lastDispatch = function.JumpTables.ContainsKey(instructions[last].Addr) ? -1 : blockIndex;
        }

        foreach (var (first, lastIndex, edges) in pending)
        {
            function.BasicBlocks.Add(new BasicBlock(instructions[first].Addr, instructions[lastIndex].Addr + 4, edges)
            {
                Instructions = instructions.Skip(first).Take(lastIndex - first + 1).ToList(),
            });
        }
        return function.BasicBlocks;
    }

    private static bool EndsBlock(uint word) =>
        A64.IsB(word) || A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word) || A64.IsBr(word) || A64.IsRet(word);

    private static uint WordOf(Instruction instruction) =>
        instruction.Bytes.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(instruction.Bytes) : 0;
}
