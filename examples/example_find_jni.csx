var entries = Image.JniEntries;
Print($"{entries.Count} JNI entry point(s) in {System.IO.Path.GetFileName(Image.Path)}");

foreach (var e in entries)
{
    var fn = Fn(e.Addr);
    string size = fn is null ? "?" : $"{fn.Size} bytes";
    int callers = XRefsTo(e.Addr).Count;
    Print($"  0x{e.Addr:X8}  {e.Description}  [{size}, {callers} reference(s)]");
}

var sigs = JniDetector.SignatureStrings(Image);
if (sigs.Count > 0)
{
    Print("");
    Print($"{sigs.Count} string(s) that look like JNI method signatures (likely RegisterNatives tables):");
    foreach (var s in sigs.Take(50))
        Print($"  0x{s.Addr:X8}  {s.Text}");
}
