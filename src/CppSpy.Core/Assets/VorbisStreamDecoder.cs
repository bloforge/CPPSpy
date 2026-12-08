using System.Numerics;

namespace CppSpy.Core.Assets;

internal sealed class VorbisStreamDecoder
{
    private const int MaxHalfBlock = 4096;
    private const int MaxBlock = 2 * MaxHalfBlock;

    private readonly VorbisIdentification _identification;
    private readonly VorbisSetup _setup;
    private readonly int _channels;
    private readonly VorbisBitReader _reader = new([]);
    private readonly VorbisMdct?[] _mdcts = new VorbisMdct?[BitOperations.Log2(MaxBlock) + 1];
    private readonly Dictionary<(int Size, int Left, int Right), float[]> _windows = [];
    private readonly float[][] _vectors;
    private readonly float[][] _curves;
    private readonly bool[] _used;
    private readonly float[] _combined;
    private readonly float[][] _combinedHolder;
    private readonly float[][] _members;
    private readonly int[] _memberChannel;
    private readonly bool[] _memberSkip;
    private readonly bool[] _groupSkip = new bool[1];
    private readonly int[][] _classes;
    private readonly int[] _floorY = new int[VorbisFloorDecoder.MaxPoints];
    private readonly int[] _floorFinal = new int[VorbisFloorDecoder.MaxPoints];
    private readonly bool[] _floorUsed = new bool[VorbisFloorDecoder.MaxPoints];
    private float[][] _raw;
    private float[][]? _previousRaw;
    private float[][] _spare;
    private int _previousSize;
    private int _previousLeftSlope;
    private long _previousStart;
    private float[][] _out;
    private int _outStart;
    private int _outEnd;

    public VorbisStreamDecoder(VorbisIdentification identification, VorbisSetup setup)
    {
        _identification = identification;
        _setup = setup;
        _channels = identification.Channels;
        _vectors = Buffers(_channels, MaxHalfBlock);
        _curves = Buffers(_channels, MaxHalfBlock);
        _used = new bool[_channels];
        _combined = new float[MaxHalfBlock * _channels];
        _combinedHolder = [_combined];
        _members = new float[_channels][];
        _memberChannel = new int[_channels];
        _memberSkip = new bool[_channels];
        _classes = new int[_channels][];
        for (int ch = 0; ch < _channels; ch++) _classes[ch] = new int[0];
        _raw = Buffers(_channels, MaxBlock);
        _spare = Buffers(_channels, MaxBlock);
        _out = Buffers(_channels, 0);
    }

    public void DecodePacket(byte[] packet)
    {
        _reader.Reset(packet);
        if (_reader.ReadBit()) return;

        int modeCount = _setup.Modes.Count;
        int modeIndex = _reader.ReadInt(VorbisBitReader.Ilog((uint)(modeCount - 1)));
        if (modeIndex >= modeCount) throw new VorbisFormatException("audio packet refers to a missing mode");
        var mode = _setup.Modes[modeIndex];
        int size = mode.BlockFlag ? _identification.BlockSizeLong : _identification.BlockSizeShort;
        if (mode.BlockFlag)
        {
            _reader.ReadBit();
            _reader.ReadBit();
        }

        int half = size / 2;
        DecodeSpectrum(_reader, _setup.Mappings[mode.Mapping], half);
        var mdct = Mdct(size);
        for (int ch = 0; ch < _channels; ch++) mdct.Inverse(_vectors[ch].AsSpan(0, half), _raw[ch].AsSpan(0, size));
        AddBlock(size);
    }

    public int Available => _outEnd - _outStart;

    public float[][] Take(int frames)
    {
        int count = Math.Min(frames, Available);
        var result = new float[_channels][];
        for (int ch = 0; ch < _channels; ch++)
        {
            result[ch] = new float[count];
            Array.Copy(_out[ch], _outStart, result[ch], 0, count);
        }
        _outStart += count;
        if (_outStart == _outEnd) _outStart = _outEnd = 0;
        return result;
    }

    public VorbisPcm Finish() => new(_channels, _identification.SampleRate, Take(Available));

    private static float[][] Buffers(int channels, int length)
    {
        var buffers = new float[channels][];
        for (int ch = 0; ch < channels; ch++) buffers[ch] = new float[length];
        return buffers;
    }

    private VorbisMdct Mdct(int size)
    {
        int index = BitOperations.Log2((uint)size);
        return _mdcts[index] ??= new VorbisMdct(size);
    }

    private float[] Window(int size, int left, int right)
    {
        var key = (size, left, right);
        if (!_windows.TryGetValue(key, out var window))
        {
            window = VorbisWindow.Build(size, left, right);
            _windows[key] = window;
        }
        return window;
    }

    private void AddBlock(int size)
    {
        if (_previousSize == 0)
        {
            Advance(size, 0, size / 2);
            return;
        }

        int slope = Math.Min(_previousSize, size) / 2;
        long start = _previousStart + 3L * _previousSize / 4 - size / 4;
        long from = _previousStart + _previousSize / 2;
        long to = start + size / 2;
        int frames = (int)(to - from);
        float[] previousWindow = Window(_previousSize, _previousLeftSlope, slope);
        float[] currentWindow = Window(size, slope, size / 2);
        Reserve(frames);
        int outBase = _outEnd;
        long previousOffset = from - _previousStart;
        long currentOffset = from - start;
        for (int ch = 0; ch < _channels; ch++)
        {
            float[] previousRaw = _previousRaw![ch];
            float[] currentRaw = _raw[ch];
            float[] output = _out[ch];
            for (int i = 0; i < frames; i++)
            {
                long previousIndex = previousOffset + i;
                long currentIndex = currentOffset + i;
                float value = 0;
                if (previousIndex >= 0 && previousIndex < _previousSize) value += previousRaw[previousIndex] * previousWindow[previousIndex];
                if (currentIndex >= 0 && currentIndex < size) value += currentRaw[currentIndex] * currentWindow[currentIndex];
                output[outBase + i] = value;
            }
        }
        _outEnd += frames;
        Advance(size, start, slope);
    }

    private void Advance(int size, long start, int leftSlope)
    {
        (_previousRaw, _raw) = (_raw, _previousRaw ?? _spare);
        _previousSize = size;
        _previousLeftSlope = leftSlope;
        _previousStart = start;
    }

    private void Reserve(int frames)
    {
        if (_outEnd + frames <= _out[0].Length) return;
        int live = Available;
        int capacity = Math.Max(_out[0].Length * 2, live + frames);
        var grown = Buffers(_channels, capacity);
        for (int ch = 0; ch < _channels; ch++) Array.Copy(_out[ch], _outStart, grown[ch], 0, live);
        _out = grown;
        _outStart = 0;
        _outEnd = live;
    }

    private void DecodeSpectrum(VorbisBitReader reader, VorbisMapping mapping, int half)
    {
        for (int ch = 0; ch < _channels; ch++)
        {
            var floor = _setup.Floors[mapping.SubmapFloor[mapping.Mux[ch]]];
            _used[ch] = VorbisFloorDecoder.Decode(reader, floor, _setup.Codebooks, half, _curves[ch], _floorY, _floorFinal, _floorUsed);
            Array.Clear(_vectors[ch], 0, half);
        }

        for (int submap = 0; submap < mapping.SubmapFloor.Length; submap++)
        {
            int members = 0;
            for (int ch = 0; ch < _channels; ch++)
            {
                if (mapping.Mux[ch] != submap) continue;
                _members[members] = _vectors[ch];
                _memberChannel[members] = ch;
                _memberSkip[members] = !_used[ch];
                members++;
            }
            if (members == 0) continue;
            var residue = _setup.Residues[mapping.SubmapResidue[submap]];
            if (residue.Type == 2)
            {
                DecodeInterleaved(reader, residue, members, half);
            }
            else
            {
                VorbisResidueDecoder.Decode(reader, residue, _setup.Codebooks, _members, members, _memberSkip, half, _classes);
            }
        }

        for (int step = mapping.Magnitudes.Length - 1; step >= 0; step--)
        {
            float[] magnitude = _vectors[mapping.Magnitudes[step]];
            float[] angle = _vectors[mapping.Angles[step]];
            for (int i = 0; i < half; i++) InverseCouple(ref magnitude[i], ref angle[i]);
        }

        for (int ch = 0; ch < _channels; ch++)
        {
            float[] curve = _curves[ch];
            float[] vector = _vectors[ch];
            bool used = _used[ch];
            for (int i = 0; i < half; i++) vector[i] *= used ? curve[i] : 0f;
        }
    }

    private void DecodeInterleaved(VorbisBitReader reader, VorbisResidue residue, int members, int half)
    {
        int length = half * members;
        Array.Clear(_combined, 0, length);
        _groupSkip[0] = true;
        for (int k = 0; k < members; k++)
        {
            if (!_memberSkip[k]) _groupSkip[0] = false;
        }
        VorbisResidueDecoder.Decode(reader, residue, _setup.Codebooks, _combinedHolder, 1, _groupSkip, length, _classes);
        for (int k = 0; k < members; k++)
        {
            float[] target = _members[k];
            for (int i = 0; i < half; i++) target[i] = _combined[i * members + k];
        }
    }

    private static void InverseCouple(ref float magnitude, ref float angle)
    {
        float m = magnitude;
        float a = angle;
        if (m > 0)
        {
            if (a > 0)
            {
                angle = m - a;
            }
            else
            {
                angle = m;
                magnitude = m + a;
            }
        }
        else
        {
            if (a > 0)
            {
                angle = m + a;
            }
            else
            {
                angle = m;
                magnitude = m - a;
            }
        }
    }
}
