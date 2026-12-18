namespace CppSpy.Core.Analysis;

public static class XRefFilter
{
    public static List<XRef> Keep(IEnumerable<XRef> references, IReadOnlySet<XRefKind> kinds) =>
        references.Where(reference => kinds.Contains(reference.Kind)).ToList();
}
