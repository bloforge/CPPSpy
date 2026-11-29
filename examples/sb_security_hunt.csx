using CppSpy.Core.Il2Cpp;

var il = Image.Il2Cpp;
if (il is null)
{
    Print("Il2Cpp program not loaded. Open libil2cpp.so with its matching");
    Print("global-metadata.dat attached (CPPSpy picks it up from the same");
    Print("folder, or File > Attach IL2CPP metadata).");
    return;
}

Print($"=== IL2CPP: {il.Types.Length} types, {il.Methods.Length} methods ===");
Print("");

string[] typeKeys = {
    "Authentication", "AuthResult", "AuthReason", "AuthService",
    "Entitlement", "Entitled",
    "Attest", "DeviceAuth", "SecurityUpdate", "PendingDays",
    "MonkeyX.Security", "SecureTitleData", "IntegrityService",
    "MetaAuth", "PlayFabAuth", "AuthProvider",
};

bool KeyMatches(string haystack) =>
    typeKeys.Any(k => haystack.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);

string FullName(TypeInfo t) =>
    string.IsNullOrEmpty(t.Namespace) ? t.Name : $"{t.Namespace}.{t.Name}";

var hits = il.Types
    .Where(t => t is not null)
    .Where(t => KeyMatches(FullName(t)))
    .OrderBy(t => FullName(t))
    .ToList();

Print($"-- {hits.Count} type(s) matching security / auth / entitlement / attest --");
foreach (var t in hits)
{
    string flags = (t.IsInterface ? "interface " : "") + (t.IsEnum ? "enum " : "") +
                   (t.IsAbstract ? "abstract " : "") + (t.IsSealed ? "sealed " : "");
    Print($"  {flags}{FullName(t)}  [image={il.Images[t.ImageIndex].ShortName}]");

    var methods = il.Methods.Where(m => m is not null && m.TypeIndex == t.Index).ToList();
    foreach (var m in methods)
    {
        string stat = m.IsStatic ? "static " : "";
        string virt = m.IsVirtual ? "virtual " : "";
        string ctor = m.IsConstructor ? " [ctor]" : "";
        string addr = m.Address == 0 ? "   (no code — abstract/generic)" : $"   0x{m.Address:X8}";
        Print($"      {stat}{virt}{m.Name}{ctor}{addr}");
    }
    Print("");
}

string[] methodKeys = {
    "SecurityUpdate", "PendingDays", "pending_days", "security_update",
    "GetSecurity", "get_IsEntitled", "get_SecurityUpdate",
    "VerifyAttest", "CheckAttest", "ValidateAttest",
    "VerifyEntitlement", "CheckEntitlement",
    "IsOutdated", "RequireUpdate", "ForceUpdate",
};

Print("-- method-name global search --");
int found = 0;
foreach (var m in il.Methods)
{
    if (m is null) continue;
    if (!methodKeys.Any(k => m.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
    var t = il.Types[m.TypeIndex];
    string addr = m.Address == 0 ? "(no code)" : $"0x{m.Address:X8}";
    Print($"  {addr}  {FullName(t)}.{m.Name}");
    found++;
}
if (found == 0) Print("  (none)");
Print("");

Print("-- strings in the binary --");
string[] stringKeys = {
    "security_update_pending_days", "pending_days", "SecurityUpdate",
    "security_update", "update_required", "requires_update",
    "SECURITY_UPDATE", "PENDING_DAYS",
};
foreach (var k in stringKeys)
{
    var ss = FindStrings(k).Take(5).ToList();
    foreach (var s in ss) Print($"  0x{s.Addr:X8}  \"{s.Text}\"");
}
Print("");

Print("Done.  Next step: double-click any address above to open the function,");
Print("then flip to the C# view (left of the disassembly) to read the recovered");
Print("source.  The branch that triggers the lockout is usually a `return` or");
Print("`throw` right after a `>` / `>=` compare on the days value.");
