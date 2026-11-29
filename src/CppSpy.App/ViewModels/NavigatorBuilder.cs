using CppSpy.Core;

namespace CppSpy.App.ViewModels;

public sealed class NavigatorModel
{
    public required IReadOnlyList<NavNode> Roots { get; init; }
    public required IReadOnlyDictionary<Function, NavNode> FunctionNodes { get; init; }
    public required NavNode BookmarkGroup { get; init; }
}

public static class NavigatorBuilder
{
    private const int MaxStringPreview = 100;

    public static NavigatorModel Build(BinaryImage image, IReadOnlyList<Bookmark> bookmarks, string? filter = null)
    {
        bool Match(string text) => string.IsNullOrEmpty(filter) || text.Contains(filter, StringComparison.OrdinalIgnoreCase);
        bool filtering = !string.IsNullOrEmpty(filter);
        var fnNodes = new Dictionary<Function, NavNode>();
        var roots = new List<NavNode>();

        NavNode Group(string title, IEnumerable<NavNode> children, bool expand = false)
        {
            var group = new NavNode(title) { IsExpanded = expand || filtering };
            foreach (var child in children) group.Children.Add(child);
            if (filtering) group.IsExpanded = group.Children.Count > 0;
            return group;
        }
        string Count(string name, int shown, int total) =>
            filtering ? $"{name} ({shown:N0} of {total:N0})" : $"{name} ({total:N0})";

        var sections = image.Sections.Where(s => s.Name.Length > 0 && Match(s.Name)).ToList();
        roots.Add(Group(Count("Sections", sections.Count, image.Sections.Count(s => s.Name.Length > 0)),
            sections.Select(s => new NavNode(s.Name, s, $"{s.Addr:X8}  {s.Size:X}  {s.Flags}"))));

        var segments = image.Segments.Where(s => Match(s.Type)).ToList();
        roots.Add(Group(Count("Segments", segments.Count, image.Segments.Count),
            segments.Select(s => new NavNode(s.Type, s, $"{s.Addr:X8}  {s.MemSize:X}  {s.Flags}"))));

        var functions = image.Functions.Where(f => Match(f.DisplayName) || Match(f.Name)).ToList();
        var fnGroup = Group(Count("Functions", functions.Count, image.Functions.Count),
            functions.Select(f =>
            {
                var node = new NavNode(f.DisplayName, f, $"{f.Addr:X8}");
                fnNodes[f] = node;
                return node;
            }), expand: true);
        roots.Add(fnGroup);

        var imports = image.Imports.Where(s => Match(s.DisplayName)).ToList();
        roots.Add(Group(Count("Imports", imports.Count, image.Imports.Count),
            imports.Select(s => new NavNode(s.DisplayName, s, s.Library))));

        var exports = image.Exports.Where(s => Match(s.DisplayName)).ToList();
        roots.Add(Group(Count("Exports", exports.Count, image.Exports.Count),
            exports.Select(s => new NavNode(s.DisplayName, s, $"{s.Addr:X8}"))));

        var strings = image.Strings.Where(s => Match(s.Text)).ToList();
        roots.Add(Group(Count("Strings", strings.Count, image.Strings.Count),
            strings.Select(s => new NavNode(Preview(s.Text), s, $"{s.Addr:X8}"))));

        var jni = image.JniEntries.Where(e => Match(e.Description) || Match(e.SymbolName)).ToList();
        var signatures = Core.Analysis.JniDetector.SignatureStrings(image).Where(s => Match(s.Text)).ToList();
        if (image.JniEntries.Count > 0 || signatures.Count > 0)
        {
            var jniGroup = Group($"JNI ({jni.Count + signatures.Count})",
                jni.Select(e => new NavNode(e.Description, e, $"{e.Addr:X8}"))
                   .Concat(signatures.Select(s => new NavNode("sig: " + s.Text, s, $"{s.Addr:X8}"))));
            roots.Add(jniGroup);
        }

        var bookmarkGroup = new NavNode("Bookmarks");
        FillBookmarks(bookmarkGroup, bookmarks);
        roots.Add(bookmarkGroup);

        if (image.Libraries.Count > 0)
            roots.Add(Group($"Libraries ({image.Libraries.Count})", image.Libraries.Select(l => new NavNode(l))));

        return new NavigatorModel { Roots = roots, FunctionNodes = fnNodes, BookmarkGroup = bookmarkGroup };
    }

    public static void FillBookmarks(NavNode group, IReadOnlyList<Bookmark> bookmarks)
    {
        group.Children.Clear();
        foreach (var bookmark in bookmarks) group.Children.Add(new NavNode(bookmark.Label, bookmark, $"{bookmark.Addr:X8}"));
        group.Header = $"Bookmarks ({bookmarks.Count})";
        group.IsExpanded = bookmarks.Count > 0;
    }

    private static string Preview(string text)
    {
        string escaped = text.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        if (escaped.Length <= MaxStringPreview) return escaped;
        int cut = char.IsHighSurrogate(escaped[MaxStringPreview - 1]) ? MaxStringPreview - 1 : MaxStringPreview;
        return escaped[..cut] + "...";
    }
}
