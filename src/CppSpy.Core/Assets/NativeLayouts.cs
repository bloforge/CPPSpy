using System.Collections.Concurrent;
using System.Globalization;

namespace CppSpy.Core.Assets;

internal static class NativeLayouts
{
    private static readonly ConcurrentDictionary<(int ClassId, int Era), TypeTree> Cache = new();

    public static TypeTree? TreeFor(int classId, string unityVersion)
    {
        if (Era(unityVersion) is not { } era) return null;
        if (Entry(classId) is not { } entry) return null;
        return Cache.GetOrAdd((classId, era), _ => Parse(entry.Trees[entry.Eras[era]]));
    }

    public static bool Covers(int classId) => Entry(classId) is not null;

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

    private static (int ClassId, string Name, int[] Eras, string[] Trees)? Entry(int classId)
    {
        foreach (var candidate in NativeLayoutTable.Classes)
        {
            if (candidate.ClassId == classId) return candidate;
        }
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
}
