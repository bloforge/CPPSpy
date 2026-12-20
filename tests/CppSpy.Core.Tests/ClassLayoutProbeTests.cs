using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ClassLayoutProbeTests
{
    private const ulong Start = 0x1000;

    [Fact]
    public void VtableStartIsTakenFromTheMethodInfoLoadMinusTheMethodField()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x140),
            ArmWords.LdrX(20, 8, 0),
        };
        Assert.Equal(0x138, ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void VtableStartIsFoundThroughAnInterfaceStyleChain()
    {
        var words = new[]
        {
            ArmWords.AddSxtw4(8, 8, 9),
            ArmWords.AddImm(0, 8, 0x130),
            ArmWords.AddImm(8, 0, 8),
            ArmWords.LdrX(20, 8, 0),
        };
        Assert.Equal(0x130, ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void VtableStartFollowsABranchToTheLoad()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x138),
            ArmWords.Branch(Start + 8, Start + 0x14),
            ArmWords.Ret,
            ArmWords.Ret,
            ArmWords.LdrX(20, 8, 8),
        };
        Assert.Equal(0x138, ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void VtableStartIsNullWhenTwoDispatchSitesDisagree()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x140),
            ArmWords.LdrX(20, 8, 0),
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x138),
            ArmWords.LdrX(20, 8, 0),
        };
        Assert.Null(ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void VtableStartIsNullWithoutADispatchSite()
    {
        Assert.Null(ClassLayoutProbe.VtableStartFromCode(new[] { ArmWords.Ret, ArmWords.Ret }, Start));
    }

    [Fact]
    public void ScaledIndexOtherThan16BytesIsNotADispatchSite()
    {
        var words = new[]
        {
            ArmWords.AddLsl(8, 8, 9, 3),
            ArmWords.AddImm(8, 8, 0x140),
            ArmWords.LdrX(20, 8, 0),
        };
        Assert.Null(ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void UnalignedCandidateIsRefused()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x13C),
            ArmWords.LdrX(20, 8, 0),
        };
        Assert.Null(ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void BranchOutsideTheWindowStopsTheChain()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x138),
            ArmWords.Branch(Start + 8, Start + 0x1000),
        };
        Assert.Null(ClassLayoutProbe.VtableStartFromCode(words, Start));
    }

    [Fact]
    public void SyntheticDispatchWordsDecodeToTheInstructionsTheyStandFor()
    {
        var words = new[]
        {
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x138),
            ArmWords.AddSxtw4(8, 8, 9),
            ArmWords.LdrX(20, 8, 8),
            ArmWords.Ret,
        };
        var instructions = CppSpy.Core.Arch.Arm64Disassembler.Disassemble(ArmWords.Bytes(words), Start);
        Assert.Equal("add", instructions[0].Mnemonic);
        Assert.Contains("lsl #4", instructions[0].OpStr);
        Assert.Equal("add", instructions[1].Mnemonic);
        Assert.Contains("#0x138", instructions[1].OpStr);
        Assert.Contains("sxtw #4", instructions[2].OpStr);
        Assert.Equal("ldr", instructions[3].Mnemonic);
        Assert.Contains("#8", instructions[3].OpStr);
        Assert.Equal("ret", instructions[4].Mnemonic);
    }

    [Fact]
    public void DetectUsesTheProbedVtableStartAndFallsBackToTheDefault()
    {
        var fixture = new ScriptRuntimeFixture().Build();
        Assert.Equal(0x138, ClassLayoutProbe.Detect(fixture.Image).VtableStart);
        fixture.RemoveExport("il2cpp_object_get_virtual_method");
        Assert.Equal(ClassLayoutInfo.Default.VtableStart, ClassLayoutProbe.Detect(fixture.Image).VtableStart);
    }
}
