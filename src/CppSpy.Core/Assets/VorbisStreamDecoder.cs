namespace CppSpy.Core.Assets;

internal sealed class VorbisStreamDecoder
{
    private readonly VorbisIdentification _identification;
    private readonly VorbisSetup _setup;
    private readonly Dictionary<int, VorbisMdct> _mdcts = [];
    private readonly List<float>[] _samples;
    private float[][]? _previousRaw;
    private int _previousSize;
    private int _previousLeftSlope;
    private long _previousStart;

    public VorbisStreamDecoder(VorbisIdentification identification, VorbisSetup setup)
    {
        _identification = identification;
        _setup = setup;
        _samples = new List<float>[identification.Channels];
        for (int ch = 0; ch < _samples.Length; ch++) _samples[ch] = [];
    }

    public void DecodePacket(byte[] packet)
    {
        var reader = new VorbisBitReader(packet);
        if (reader.ReadBit()) return;

        int modeCount = _setup.Modes.Count;
        int modeIndex = reader.ReadInt(VorbisBitReader.Ilog((uint)(modeCount - 1)));
        if (modeIndex >= modeCount) throw new VorbisFormatException("audio packet refers to a missing mode");
        var mode = _setup.Modes[modeIndex];
        int size = mode.BlockFlag ? _identification.BlockSizeLong : _identification.BlockSizeShort;
        if (mode.BlockFlag)
        {
            reader.ReadBit();
            reader.ReadBit();
        }

        float[][] spectrum = DecodeSpectrum(reader, _setup.Mappings[mode.Mapping], size / 2);
        var raw = new float[_identification.Channels][];
        for (int ch = 0; ch < raw.Length; ch++)
        {
            raw[ch] = new float[size];
            Mdct(size).Inverse(spectrum[ch], raw[ch]);
        }
        AddBlock(size, raw);
    }

    public VorbisPcm Finish() => new(_identification.Channels, _identification.SampleRate, _samples.Select(channel => channel.ToArray()).ToArray());

    private VorbisMdct Mdct(int size)
    {
        if (!_mdcts.TryGetValue(size, out var mdct))
        {
            mdct = new VorbisMdct(size);
            _mdcts[size] = mdct;
        }
        return mdct;
    }

    private void AddBlock(int size, float[][] raw)
    {
        if (_previousRaw is null)
        {
            _previousRaw = raw;
            _previousSize = size;
            _previousLeftSlope = size / 2;
            _previousStart = 0;
            return;
        }

        int slope = Math.Min(_previousSize, size) / 2;
        long start = _previousStart + 3L * _previousSize / 4 - size / 4;
        long from = _previousStart + _previousSize / 2;
        long to = start + size / 2;
        float[] previousWindow = VorbisWindow.Build(_previousSize, _previousLeftSlope, slope);
        float[] currentWindow = VorbisWindow.Build(size, slope, size / 2);
        for (long t = from; t < to; t++)
        {
            long previousIndex = t - _previousStart;
            long currentIndex = t - start;
            for (int ch = 0; ch < raw.Length; ch++)
            {
                float value = 0;
                if (previousIndex >= 0 && previousIndex < _previousSize) value += _previousRaw[ch][previousIndex] * previousWindow[previousIndex];
                if (currentIndex >= 0 && currentIndex < size) value += raw[ch][currentIndex] * currentWindow[currentIndex];
                _samples[ch].Add(value);
            }
        }

        _previousRaw = raw;
        _previousSize = size;
        _previousLeftSlope = slope;
        _previousStart = start;
    }

    private float[][] DecodeSpectrum(VorbisBitReader reader, VorbisMapping mapping, int size)
    {
        int channels = _identification.Channels;
        int submapCount = mapping.SubmapFloor.Length;
        var curves = new float[]?[channels];
        for (int ch = 0; ch < channels; ch++)
        {
            var floor = _setup.Floors[mapping.SubmapFloor[mapping.Mux[ch]]];
            curves[ch] = VorbisFloorDecoder.Decode(reader, floor, _setup.Codebooks, size);
        }

        var vectors = new float[channels][];
        for (int ch = 0; ch < channels; ch++) vectors[ch] = new float[size];
        for (int submap = 0; submap < submapCount; submap++)
        {
            int[] members = Enumerable.Range(0, channels).Where(ch => mapping.Mux[ch] == submap).ToArray();
            if (members.Length == 0) continue;
            var residue = _setup.Residues[mapping.SubmapResidue[submap]];
            var skip = members.Select(ch => curves[ch] is null).ToArray();
            if (residue.Type == 2)
            {
                DecodeInterleaved(reader, residue, members, vectors, skip, size);
            }
            else
            {
                VorbisResidueDecoder.Decode(reader, residue, _setup.Codebooks, members.Select(ch => vectors[ch]).ToArray(), skip, size);
            }
        }

        for (int step = mapping.Magnitudes.Length - 1; step >= 0; step--)
        {
            float[] magnitude = vectors[mapping.Magnitudes[step]];
            float[] angle = vectors[mapping.Angles[step]];
            for (int i = 0; i < size; i++) InverseCouple(ref magnitude[i], ref angle[i]);
        }

        for (int ch = 0; ch < channels; ch++)
        {
            float[] curve = curves[ch] ?? new float[size];
            for (int i = 0; i < size; i++) vectors[ch][i] *= curve[i];
        }
        return vectors;
    }

    private void DecodeInterleaved(VorbisBitReader reader, VorbisResidue residue, int[] members, float[][] vectors, bool[] skip, int size)
    {
        int group = members.Length;
        var combined = new float[size * group];
        VorbisResidueDecoder.Decode(reader, residue, _setup.Codebooks, [combined], [skip.All(value => value)], size * group);
        for (int k = 0; k < group; k++)
        {
            for (int i = 0; i < size; i++) vectors[members[k]][i] = combined[i * group + k];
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
