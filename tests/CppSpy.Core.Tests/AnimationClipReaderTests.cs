using System.IO;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AnimationClipReaderTests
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

        public Writer Z(int count)
        {
            _stream.Write(new byte[count]);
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

        public Writer Vec3(float x, float y, float z) => F(x).F(y).F(z);

        public byte[] ToArray() => _stream.ToArray();
    }

    private static readonly (int Major, int Minor) Unity2021 = (2021, 3);

    private static void Key3(Writer w, float time, float x, float y, float z)
    {
        w.F(time).Vec3(x, y, z).Vec3(0, 0, 0).Vec3(0, 0, 0).I(0).Vec3(0, 0, 0).Vec3(0, 0, 0);
    }

    private static byte[] Clip()
    {
        var w = new Writer().S("Idle").B(true).B(false).B(true).A();
        w.I(0).I(0).I(0);
        w.I(1);
        w.I(2);
        Key3(w, 0f, 1f, 2f, 3f);
        Key3(w, 1.5f, 4f, 5f, 6f);
        w.I(0).I(0).I(0).S("Hips");
        w.I(0);
        w.I(1);
        w.I(1);
        w.F(2.25f).F(1f).F(0f).F(0f).I(0).F(0f).F(0f);
        w.I(0).I(0).I(0).S("m_Weight").S("Arm").I(0).Z(12);
        w.I(0);
        w.F(30f).I(2).Z(24);
        w.I(0);
        w.Z(40).Z(12).Z(16).I(0);
        w.Z(40).I(0).Z(16);
        w.Z(40).I(0).Z(16);
        w.I(0).I(0);
        w.Z(40).Z(40).Z(40).Z(40).Z(12);
        w.I(0).I(0);
        w.I(0).I(0).F(0f).F(0f).I(0);
        w.I(0);
        w.F(0f).F(1.5f).Z(16);
        w.I(0).I(0).I(0);
        w.B(false).B(true).B(false).B(false).B(false).B(false).B(false).B(false).B(false).B(false).B(false).A();
        w.I(0).I(0);
        w.B(false).B(false).A();
        w.I(1).F(0.75f).S("Hit").S("").Z(12).F(2.5f).I(7).I(0);
        return w.ToArray();
    }

    [Fact]
    public void ReadsLengthCurvesPathsAndEvents()
    {
        var read = AnimationClipReader.ParseFields(Clip(), Unity2021, false);

        Assert.True(read.IsOk, read.Error);
        var clip = read.Value!;
        Assert.Equal("Idle", clip.Name);
        Assert.True(clip.Legacy);
        Assert.False(clip.Compressed);
        Assert.True(clip.LoopTime);
        Assert.Equal(2, clip.WrapMode);
        Assert.Equal(30f, clip.SampleRate);
        Assert.Equal(2.25f, clip.Length);
        Assert.Equal(0, clip.RotationCurves);
        Assert.Equal(1, clip.PositionCurves);
        Assert.Equal(1, clip.FloatCurves);
        Assert.Equal(["Arm", "Hips"], clip.Paths);
        var animationEvent = Assert.Single(clip.Events);
        Assert.Equal(new AnimationClipReader.Event(0.75f, "Hit", "", 7, 2.5f), animationEvent);
    }

    [Fact]
    public void RejectsAClipThatEndsEarly()
    {
        var bytes = Clip();
        var read = AnimationClipReader.ParseFields(bytes[..40], Unity2021, false);

        Assert.False(read.IsOk);
    }

    [Fact]
    public void RejectsAKeyframeCountThatRunsPastTheObject()
    {
        var bytes = new Writer().S("Bad").B(true).B(false).B(false).A().I(0).I(0).I(0).I(int.MaxValue).ToArray();
        var read = AnimationClipReader.ParseFields(bytes, Unity2021, false);

        Assert.False(read.IsOk);
    }
}
