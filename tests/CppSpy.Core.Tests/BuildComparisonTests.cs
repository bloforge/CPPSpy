using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class BuildComparisonTests
{
    private static BuildChange Change(BuildChangeKind kind, BuildMemberKind member, string type, string name, string detail = "") =>
        new(kind, member, type, name, detail, -1, -1, -1, -1);

    private static readonly BuildComparison Sample = new(new[]
    {
        Change(BuildChangeKind.Added, BuildMemberKind.Type, "Shop", "Shop"),
        Change(BuildChangeKind.Changed, BuildMemberKind.Method, "Player", "Jump()", "40 -> 48 bytes"),
        Change(BuildChangeKind.Changed, BuildMemberKind.Field, "Player", "speed", "offset 0x10 -> 0x18"),
        Change(BuildChangeKind.Removed, BuildMemberKind.String, "", "a`b"),
    }, 10, 20);

    [Fact]
    public void SummaryCountsEachKind() =>
        Assert.Equal("Types: 1 added, 0 removed. Methods: 0 added, 0 removed, 1 changed. Fields: 0 added, 0 removed, 1 changed. Strings: 0 added, 1 removed", Sample.Summary());

    [Fact]
    public void MarkdownGroupsChangesAndNamesMembersByType()
    {
        string markdown = Sample.ToMarkdown("old.apk", "new.apk");
        Assert.Contains("## Types added\n\n- `Shop`\n", markdown);
        Assert.Contains("## Methods changed\n\n- `Player.Jump()`: `40 -> 48 bytes`\n", markdown);
        Assert.Contains("## Fields changed\n\n- `Player.speed`: `offset 0x10 -> 0x18`\n", markdown);
    }

    [Fact]
    public void MarkdownKeepsBackticksOutOfCodeSpans() => Assert.Contains("- `a'b`\n", Sample.ToMarkdown("old", "new"));
}
