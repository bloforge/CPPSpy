using System.IO;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AnimatorControllerReaderTests
{
    private sealed class Writer
    {
        private readonly MemoryStream _stream = new();

        public Writer I(int value)
        {
            _stream.Write(BitConverter.GetBytes(value));
            return this;
        }

        public Writer F(float value) => I(BitConverter.SingleToInt32Bits(value));

        public Writer B(bool value)
        {
            _stream.WriteByte(value ? (byte)1 : (byte)0);
            return this;
        }

        public Writer S(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            I(bytes.Length);
            _stream.Write(bytes);
            return A();
        }

        public Writer A()
        {
            while (_stream.Length % 4 != 0) _stream.WriteByte(0);
            return this;
        }

        public byte[] ToArray() => _stream.ToArray();
    }

    private static readonly (int Major, int Minor) Unity2021 = (2021, 3);

    private static byte[] Controller()
    {
        var w = new Writer().S("Ctl").I(0);
        w.I(1).I(0).I(0).I(0).I(0).I(0).I(0).I(5).I(0).F(1f).B(false).B(false).A();
        w.I(1);
        w.I(1);
        w.I(1);
        w.I(1).I(1).I(2).F(0.5f).F(0f);
        w.I(7).I(8).I(0).I(0).F(0.25f).F(0f).F(0f).B(true).B(false).A().I(0).B(false).B(true).A();
        w.I(0);
        w.I(0);
        w.I(9).I(0).I(0).I(0).I(0).I(0).I(0).I(0).F(1f).F(0f).B(false).B(true).B(true).B(false).A();
        w.I(0);
        w.I(0).I(0).I(0);
        w.I(1).I(11).I(1).I(0);
        w.I(0).I(0).I(0).I(1).F(0.5f).I(0).I(0);
        w.I(4);
        w.I(5).S("Base Layer");
        w.I(9).S("Walk");
        w.I(8).S("Walk -> Run");
        w.I(11).S("Speed");
        w.I(0);
        w.I(0).I(0).I(0).I(1);
        return w.ToArray();
    }

    [Fact]
    public void ReadsParametersLayersStatesAndTransitionsByName()
    {
        var read = AnimatorControllerReader.ParseFields(Controller(), Unity2021, false);

        Assert.True(read.IsOk, read.Error);
        var controller = read.Value!;
        Assert.Equal("Ctl", controller.Name);
        Assert.Equal([new AnimatorControllerReader.Parameter("Speed", "float")], controller.Parameters);
        Assert.Equal([new AnimatorControllerReader.Layer("Base Layer", 1f, 0)], controller.Layers);
        var machine = Assert.Single(controller.StateMachines);
        Assert.Equal(string.Empty, machine.DefaultState);
        var state = Assert.Single(machine.States);
        Assert.Equal("Walk", state.Name);
        Assert.Equal(1f, state.Speed);
        Assert.True(state.Loop);
        Assert.Equal(0, state.BlendTrees);
        Assert.Equal(["Walk -> Run"], state.Transitions);
        Assert.Empty(machine.AnyStateTransitions);
        Assert.Equal(0, controller.ClipCount);
    }

    [Fact]
    public void RejectsAControllerThatEndsInsideTheLayers()
    {
        var bytes = Controller()[..30];
        var read = AnimatorControllerReader.ParseFields(bytes, Unity2021, false);

        Assert.False(read.IsOk);
    }
}
