using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CppSpy.Core.Assets;

internal static class NativeLayouts
{
    private const string ResourceName = "NativeLayouts.gz";
    private const int EraCount = 4;

    private static readonly Lazy<Table> Loaded = new(Load);
    private static readonly ConcurrentDictionary<int, TypeTree?> Parsed = new();

    public static TypeTree? TreeFor(int classId, string unityVersion)
    {
        if (Era(unityVersion) is not { } era) return null;
        var table = Loaded.Value;
        if (!table.Classes.TryGetValue(classId, out var entry) || (uint)era >= (uint)entry.Eras.Length) return null;
        int index = entry.Eras[era];
        if ((uint)index >= (uint)table.Trees.Count) return null;
        return Parsed.GetOrAdd(index, key => ParseOrNull(table.Trees[key]));
    }

    private static TypeTree? ParseOrNull(string text)
    {
        try
        {
            return Parse(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool Covers(int classId) => Loaded.Value.Classes.ContainsKey(classId);

    public static int? Era(string unityVersion)
    {
        var parts = unityVersion.Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)) return null;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)) return null;
        if (major >= 6000) return 3;
        if (major >= 2023 || (major == 2022 && minor >= 2)) return 2;
        if (major is 2021 or 2022) return 1;
        if (major == 2020 || (major == 2019 && minor >= 4)) return 0;
        return null;
    }

    internal static TypeTree Parse(string text)
    {
        var nodes = new List<TypeTreeNode>();
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split('|');
            if (parts.Length != 4) throw new FormatException($"bad layout line: {raw}");
            int level = int.Parse(parts[0], CultureInfo.InvariantCulture);
            int meta = unchecked((int)uint.Parse(parts[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            nodes.Add(new TypeTreeNode(1, level, 0, parts[1], parts[2], 0, nodes.Count, meta));
        }
        return new TypeTree(nodes);
    }

    private static Table Load()
    {
        var classes = new Dictionary<int, ClassEntry>();
        var trees = new List<string>();
        try
        {
            using var resource = typeof(NativeLayouts).Assembly.GetManifestResourceStream(ResourceName);
            if (resource is null) return new Table(classes, trees);
            using var gzip = new GZipStream(resource, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            var current = new StringBuilder();
            bool open = false;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (line.StartsWith("T ", StringComparison.Ordinal))
                {
                    if (open) trees.Add(current.ToString());
                    current.Clear();
                    open = true;
                    continue;
                }
                if (line.StartsWith("C ", StringComparison.Ordinal))
                {
                    if (open) trees.Add(current.ToString());
                    open = false;
                    current.Clear();
                    AddClass(classes, line);
                    continue;
                }
                if (open) current.Append(line).Append('\n');
            }
            if (open) trees.Add(current.ToString());
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or FormatException)
        {
            return new Table(new Dictionary<int, ClassEntry>(), new List<string>());
        }
        return new Table(classes, trees);
    }

    private static void AddClass(Dictionary<int, ClassEntry> classes, string line)
    {
        var parts = line.Split(' ');
        if (parts.Length != 3 + EraCount) throw new FormatException("bad class line");
        int classId = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var eras = new int[EraCount];
        for (int i = 0; i < EraCount; i++) eras[i] = int.Parse(parts[3 + i], CultureInfo.InvariantCulture);
        classes[classId] = new ClassEntry(parts[2], eras);
    }

    private sealed record ClassEntry(string Name, int[] Eras);

    private sealed record Table(IReadOnlyDictionary<int, ClassEntry> Classes, IReadOnlyList<string> Trees);
}
