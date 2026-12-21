namespace CppSpy.Core.Scripting.Emit;

internal static class ArgumentLayout
{
    public const int RegisterCount = 8;

    public static List<ArgumentLocation> Assign(IReadOnlyList<ArgumentType> types)
    {
        var locations = new List<ArgumentLocation>(types.Count);
        int integer = 0, floating = 0, stack = 0;
        foreach (var (type, shape) in types)
        {
            if (shape is not { } value || value.IsIndirect)
            {
                if (type.IsFloat && floating < RegisterCount) locations.Add(new ArgumentLocation(false, floating++, type));
                else if (!type.IsFloat && integer < RegisterCount) locations.Add(new ArgumentLocation(false, integer++, type));
                else locations.Add(new ArgumentLocation(true, stack++, type));
                continue;
            }
            if (value.IsHomogeneous)
            {
                if (floating + value.Count <= RegisterCount)
                {
                    locations.Add(new ArgumentLocation(false, floating, type, value));
                    floating += value.Count;
                }
                else
                {
                    floating = RegisterCount;
                    locations.Add(new ArgumentLocation(true, stack, type, value));
                    stack += value.Units;
                }
                continue;
            }
            if (integer + value.Units <= RegisterCount)
            {
                locations.Add(new ArgumentLocation(false, integer, type, value));
                integer += value.Units;
            }
            else
            {
                integer = RegisterCount;
                locations.Add(new ArgumentLocation(true, stack, type, value));
                stack += value.Units;
            }
        }
        return locations;
    }
}
