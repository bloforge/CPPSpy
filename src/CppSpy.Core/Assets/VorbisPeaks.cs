namespace CppSpy.Core.Assets;

public sealed record VorbisPeaks(int Channels, int SampleRate, long Frames, int FramesPerBucket, float[] Minimum, float[] Maximum);
