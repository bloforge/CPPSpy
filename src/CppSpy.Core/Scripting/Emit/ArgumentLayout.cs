namespace CppSpy.Core.Scripting.Emit;

internal static class ArgumentLayout
{
    public const int RegisterCount = 8;

    public static List<ArgumentLocation> Assign(IReadOnlyList<Scalar> types)
    {
        var locations = new List<ArgumentLocation>(types.Count);
        int integer = 0, floating = 0, stack = 0;
        foreach (var type in types)
        {
            if (type.IsFloat && floating < RegisterCount) locations.Add(new ArgumentLocation(false, floating++, type));
            else if (!type.IsFloat && integer < RegisterCount) locations.Add(new ArgumentLocation(false, integer++, type));
            else locations.Add(new ArgumentLocation(true, stack++, type));
        }
        return locations;
    }
}
