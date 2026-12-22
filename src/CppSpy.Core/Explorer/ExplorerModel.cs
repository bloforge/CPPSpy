namespace CppSpy.Core.Explorer;

public enum NodeKind
{
    Group, Page, Assembly, Namespace, Class, StaticClass, Struct, Interface, Enum, Delegate,
    Method, Constructor, Field, Property, Event, GenericMethod, Script,
    Function, PltStub, String, Literal, Section, Segment, Import, Export, Library, Jni, Bookmark, Patch, Secret, Hook, PackageFile,
}

public readonly record struct TypeTag(int TypeDef);

public readonly record struct ScriptTag(int TypeDef);
public readonly record struct MethodTag(int Method);
public readonly record struct FieldTag(int Field);
public readonly record struct PropertyTag(int Property, int TypeDef, int Method);
public readonly record struct EventTag(int Event, int TypeDef, int Method);
public readonly record struct LiteralTag(int Index);
public readonly record struct HookTag(int Id, bool Disabled = false);

public sealed class ExplorerNode
{
    public required NodeKind Kind { get; init; }
    public required string Title { get; init; }
    public string? Detail { get; init; }

    public int Count { get; init; } = -1;

    public object? Tag { get; init; }

    public Func<IReadOnlyList<ExplorerNode>>? Loader { get; init; }

    public bool Expanded { get; init; }
    public bool HasChildren => Loader is not null;

    public IReadOnlyList<ExplorerNode> LoadChildren() => Loader?.Invoke() ?? Array.Empty<ExplorerNode>();
}
