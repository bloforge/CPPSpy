using System.Globalization;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Explorer;

public static class PackageNodes
{
    public static ExplorerNode Group(IReadOnlyList<PackageFile> files) => new()
    {
        Kind = NodeKind.Group,
        Title = "Package files",
        Count = files.Count,
        Detail = files.Count.ToString("N0", CultureInfo.InvariantCulture),
        Loader = () => Folder(files, ""),
    };

    private static IReadOnlyList<ExplorerNode> Folder(IReadOnlyList<PackageFile> files, string prefix)
    {
        var folders = new SortedDictionary<string, List<PackageFile>>(StringComparer.OrdinalIgnoreCase);
        var leaves = new List<PackageFile>();
        foreach (var file in files)
        {
            int slash = file.Name.IndexOf('/', prefix.Length);
            if (slash < 0) { leaves.Add(file); continue; }
            string name = file.Name[prefix.Length..slash];
            if (!folders.TryGetValue(name, out var inside)) folders[name] = inside = new List<PackageFile>();
            inside.Add(file);
        }
        var nodes = folders.Select(folder => FolderNode(folder.Key, prefix + folder.Key, folder.Value, leaves)).ToList();
        nodes.AddRange(leaves.Where(file => !folders.ContainsKey(file.Name[prefix.Length..]))
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .Select(file => Leaf(file, file.Name[prefix.Length..])));
        return ExplorerBuilder.PagedLeaves(nodes);
    }

    private static ExplorerNode FolderNode(string title, string path, List<PackageFile> inside, List<PackageFile> leaves) => new()
    {
        Kind = NodeKind.Group,
        Title = title,
        Count = inside.Count,
        Detail = inside.Count.ToString("N0", CultureInfo.InvariantCulture),
        Tag = leaves.FirstOrDefault(file => file.Name == path),
        Loader = () => Folder(inside, path + "/"),
    };

    private static ExplorerNode Leaf(PackageFile file, string title) => new()
    {
        Kind = NodeKind.PackageFile,
        Title = title,
        Tag = file,
        Detail = SizeText(file.Length),
    };

    private static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:N1} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1048576.0:N1} MB"),
    };
}
