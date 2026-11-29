using System.Collections;
using System.Text;
using CppSpy.Core;

namespace CppSpy.App.ViewModels;

public sealed record HexRow(long Offset, string Text);

public sealed class HexRowList : IList
{
    public const int BytesPerRow = 16;
    private readonly BinaryImage _image;

    public HexRowList(BinaryImage image) => _image = image;

    public int Count => (_image.Raw.Length + BytesPerRow - 1) / BytesPerRow;

    public object? this[int index]
    {
        get => Make(index);
        set => throw new NotSupportedException();
    }

    public int IndexOf(object? value) => value is HexRow r ? (int)(r.Offset / BytesPerRow) : -1;
    public bool Contains(object? value)
    {
        int i = IndexOf(value);
        return i >= 0 && i < Count;
    }

    private HexRow Make(int index)
    {
        var raw = _image.Raw;
        int offset = index * BytesPerRow;
        int count = Math.Min(BytesPerRow, raw.Length - offset);

        var builder = new StringBuilder(96);
        builder.Append(offset.ToString("X8")).Append("  ");
        builder.Append(_image.OffsetToVaddr((ulong)offset) is { } vaddr ? vaddr.ToString("X8") : "--------").Append("   ");
        for (int col = 0; col < BytesPerRow; col++)
        {
            builder.Append(col < count ? raw[offset + col].ToString("x2") : "  ").Append(' ');
            if (col == 7) builder.Append(' ');
        }
        builder.Append(" |");
        for (int col = 0; col < count; col++)
        {
            byte byteValue = raw[offset + col];
            builder.Append(byteValue is >= 0x20 and <= 0x7E ? (char)byteValue : '.');
        }
        builder.Append('|');
        return new HexRow(offset, builder.ToString());
    }

    public IEnumerator GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return Make(i);
    }

    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public void CopyTo(Array array, int index) { foreach (var row in this) array.SetValue(row, index++); }
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}
