using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class GotoChainsTests
{
    [Fact]
    public void GotoToALabelThatJumpsOnIsRetargeted()
    {
        Block first = new(0x10), second = new(0x20);
        var nodes = new List<Node> { new GotoNode(first), new ThrowNode(new Const(0)), new LabelNode(first), new GotoNode(second), new LabelNode(second), new ReturnNode(new Const(1)) };
        GotoChains.Collapse(nodes);
        Assert.Same(second, Assert.IsType<GotoNode>(nodes[0]).Target);
    }

    [Fact]
    public void GotoToALabelThatReturnsBecomesReturn()
    {
        Block exit = new(0x10);
        var nodes = new List<Node> { new GotoNode(exit), new ThrowNode(new Const(0)), new LabelNode(exit), new ReturnNode(null) };
        GotoChains.Collapse(nodes);
        Assert.Null(Assert.IsType<ReturnNode>(nodes[0]).Value);
    }

    [Fact]
    public void SelfLoopIsLeftAlone()
    {
        Block loop = new(0x10);
        var nodes = new List<Node> { new LabelNode(loop), new GotoNode(loop) };
        GotoChains.Collapse(nodes);
        Assert.Same(loop, Assert.IsType<GotoNode>(nodes[1]).Target);
    }
}
