var rows = Image.Imports
    .Select(i => new
    {
        i.Name,
        Library = i.Library ?? "(unknown)",
        Calls = i.PltAddr == 0 ? 0 : XRefsTo(i.PltAddr).Count,
    })
    .OrderBy(r => r.Library)
    .ThenByDescending(r => r.Calls);

foreach (var group in rows.GroupBy(r => r.Library))
{
    Print($"{group.Key}  ({group.Count()} imports)");
    foreach (var r in group.Take(25))
        Print($"    {r.Calls,5}  {r.Name}");
}
