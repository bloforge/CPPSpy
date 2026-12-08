namespace CppSpy.Core.Il2Cpp;

public sealed record CodeAnchor(RefKind? Kind, int Id, int Occurrence, double Fraction);

public static class CodeAnchors
{
    public static CodeAnchor Capture(SourceDoc doc, int offset)
    {
        double fraction = doc.Text.Length == 0 ? 0 : Math.Clamp((double)offset / doc.Text.Length, 0, 1);
        if (doc.RefAt(offset) is not { } reference) return new CodeAnchor(null, -1, 0, fraction);
        int occurrence = 0;
        foreach (var other in doc.Refs)
        {
            if (other.Start >= reference.Start) break;
            if (other.Kind == reference.Kind && other.Id == reference.Id) occurrence++;
        }
        return new CodeAnchor(reference.Kind, reference.Id, occurrence, fraction);
    }

    public static int Resolve(SourceDoc doc, CodeAnchor anchor)
    {
        if (anchor.Kind is { } kind)
        {
            int seen = 0, found = -1;
            foreach (var reference in doc.Refs)
            {
                if (reference.Kind != kind || reference.Id != anchor.Id) continue;
                if (seen == anchor.Occurrence) return reference.Start;
                found = reference.Start;
                seen++;
            }
            if (found >= 0) return found;
        }
        return (int)Math.Round(anchor.Fraction * doc.Text.Length);
    }
}
