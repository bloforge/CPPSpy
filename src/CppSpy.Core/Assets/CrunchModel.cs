namespace CppSpy.Core.Assets;

internal sealed class CrunchModel
{
    private const int MaxCodeLength = 16;

    private readonly int[] _count = new int[MaxCodeLength + 1];
    private readonly int[] _first = new int[MaxCodeLength + 1];
    private readonly int[] _valuePointer = new int[MaxCodeLength + 1];
    private int[] _sorted = [];

    public int Symbols { get; private set; }

    public static CrunchModel? FromCodeSizes(int[] sizes)
    {
        var model = new CrunchModel { Symbols = sizes.Length };
        if (sizes.Length == 0) return model;
        foreach (int size in sizes)
        {
            if (size is < 0 or > MaxCodeLength) return null;
            if (size > 0) model._count[size]++;
        }
        int code = 0;
        int position = 0;
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            model._first[length] = code;
            model._valuePointer[length] = position;
            code = (code + model._count[length]) << 1;
            position += model._count[length];
        }
        model._sorted = new int[position];
        var fill = new int[MaxCodeLength + 1];
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            for (int symbol = 0; symbol < sizes.Length; symbol++)
            {
                if (sizes[symbol] != length) continue;
                model._sorted[model._valuePointer[length] + fill[length]++] = symbol;
            }
        }
        return model;
    }

    public int Decode(CrunchBitReader reader)
    {
        if (Symbols == 0) return -1;
        int code = 0;
        for (int length = 1; length <= MaxCodeLength; length++)
        {
            code = code << 1 | reader.Bit();
            int offset = code - _first[length];
            if (_count[length] > 0 && offset >= 0 && offset < _count[length])
                return _sorted[_valuePointer[length] + offset];
        }
        return -1;
    }
}
