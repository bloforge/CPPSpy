using System.Text;

namespace CppSpy.Core.Il2Cpp;

public sealed record BuildComparison(IReadOnlyList<BuildChange> Changes, int TypesMatched, int MethodsCompared)
{
    public string Summary()
    {
        var counts = Changes.GroupBy(change => (change.Member, change.Kind)).ToDictionary(group => group.Key, group => group.Count());
        int Count(BuildMemberKind member, BuildChangeKind kind) => counts.GetValueOrDefault((member, kind));
        string Part(BuildMemberKind member, string name) =>
            $"{name}: {Count(member, BuildChangeKind.Added):N0} added, {Count(member, BuildChangeKind.Removed):N0} removed"
            + (member is BuildMemberKind.Method or BuildMemberKind.Field ? $", {Count(member, BuildChangeKind.Changed):N0} changed" : "");
        return string.Join(". ", Part(BuildMemberKind.Type, "Types"), Part(BuildMemberKind.Method, "Methods"), Part(BuildMemberKind.Field, "Fields"), Part(BuildMemberKind.String, "Strings"));
    }

    public string ToMarkdown(string oldName, string newName)
    {
        var builder = new StringBuilder();
        builder.Append("# Build comparison\n\nOld build: ").Append(oldName).Append("  \nNew build: ").Append(newName).Append("\n\n").Append(Summary()).Append(".\n");
        foreach (var group in Changes.GroupBy(change => (change.Member, change.Kind)).OrderBy(group => group.Key))
        {
            builder.Append("\n## ").Append(group.Key.Member).Append("s ").Append(group.Key.Kind.ToString().ToLowerInvariant()).Append("\n\n");
            foreach (var change in group)
            {
                string name = change.Member is BuildMemberKind.Type or BuildMemberKind.String ? change.Name : change.TypeName + "." + change.Name;
                builder.Append("- ").Append(CodeSpan(name));
                if (change.Detail.Length > 0) builder.Append(": ").Append(CodeSpan(change.Detail));
                builder.Append('\n');
            }
        }
        return builder.ToString();
    }

    private static string CodeSpan(string text) => "`" + text.Replace('`', '\'') + "`";
}
