namespace CppSpy.Core.Il2Cpp;

public static class CodeUses
{
    public static bool SameSymbol(CodeRef first, CodeRef second) =>
        first.Kind is not RefKind.Address && first.Kind == second.Kind && first.Id == second.Id
        && (first.Kind is not RefKind.Variable || first.Name == second.Name);

    public static IReadOnlyList<CodeRef> Of(SourceDoc doc, CodeRef reference)
    {
        var uses = new List<CodeRef>();
        foreach (var other in doc.Refs)
            if (SameSymbol(other, reference)) uses.Add(other);
        return uses;
    }
}
