using System.Text;

namespace CppSpy.Core.Il2Cpp;

public enum RefKind { Type, Method, Field, Property, Event, GenericMethod, Address, Variable }

public readonly record struct CodeRef(int Start, int Length, RefKind Kind, int Id, string? Name = null);

public sealed class SourceDoc
{
    public required string Text { get; init; }
    public required IReadOnlyList<CodeRef> Refs { get; init; }

    public required IReadOnlyDictionary<int, int> MethodAnchors { get; init; }
    public required IReadOnlyDictionary<int, int> TypeAnchors { get; init; }
    public required IReadOnlyDictionary<int, int> FieldAnchors { get; init; }

    public CodeRef? RefAt(int offset)
    {
        int lo = 0, hi = Refs.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            var reference = Refs[mid];
            if (offset < reference.Start) hi = mid - 1;
            else if (offset >= reference.Start + reference.Length) lo = mid + 1;
            else return reference;
        }
        return null;
    }
}

public sealed class SourceBuilder
{
    private readonly StringBuilder _sb = new();
    private readonly List<CodeRef> _refs = new();
    private readonly Dictionary<int, int> _methods = new(), _types = new(), _fields = new();
    private int _indent;
    private bool _atLineStart = true;

    public int Position => _sb.Length;

    public void Indent() => _indent++;
    public void Unindent() => _indent = Math.Max(0, _indent - 1);

    private void Pad()
    {
        if (!_atLineStart) return;
        _sb.Append(' ', _indent * 4);
        _atLineStart = false;
    }

    public SourceBuilder Write(string text)
    {
        if (text.Length == 0) return this;
        Pad();
        _sb.Append(text);
        return this;
    }

    public SourceBuilder Ref(string text, RefKind kind, int id, string? name = null)
    {
        Pad();
        _refs.Add(new CodeRef(_sb.Length, text.Length, kind, id, name));
        _sb.Append(text);
        return this;
    }

    public SourceBuilder Line(string text = "")
    {
        if (text.Length > 0) Write(text);
        _sb.Append('\n');
        _atLineStart = true;
        return this;
    }

    public void AnchorMethod(int methodIndex) { Pad(); _methods[methodIndex] = _sb.Length; }
    public void AnchorType(int typeIndex) { Pad(); _types[typeIndex] = _sb.Length; }
    public void AnchorField(int fieldIndex) { Pad(); _fields[fieldIndex] = _sb.Length; }

    public SourceDoc Build() => new()
    {
        Text = _sb.ToString(),
        Refs = _refs,
        MethodAnchors = _methods,
        TypeAnchors = _types,
        FieldAnchors = _fields,
    };
}
