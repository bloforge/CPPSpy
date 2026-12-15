using System.Text;
using System.Text.Json;
using static System.Net.WebUtility;

namespace CppSpy.Core.Il2Cpp;

public static class HtmlDumpExporter
{
    private sealed record Page(string File, string Assembly, string Namespace, List<int> Types);

    private const string Style = "<meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"light dark\"><style>"
        + ":root{--bg:#fff;--fg:#1e1e1e;--muted:#6a6a6a;--link:#0b5cad;--line:#ddd}"
        + "@media(prefers-color-scheme:dark){:root{--bg:#1e1e1e;--fg:#d4d4d4;--muted:#8a8a8a;--link:#6cb6ff;--line:#3a3a3a}}"
        + "body{background:var(--bg);color:var(--fg);font:14px/1.45 Consolas,Menlo,monospace;margin:24px}"
        + "a{color:var(--link);text-decoration:none}a:hover{text-decoration:underline}"
        + "h2{border-top:1px solid var(--line);padding-top:12px}.m{color:var(--muted)}"
        + "table{border-collapse:collapse}td{padding:1px 12px 1px 0;vertical-align:top}"
        + "input{font:inherit;width:100%;max-width:640px;padding:6px;background:var(--bg);color:var(--fg);border:1px solid var(--line)}"
        + "</style>";

    private const string Script = "<script>"
        + "var d=JSON.parse(document.getElementById('d').textContent),q=document.getElementById('q'),r=document.getElementById('r');"
        + "function e(s){return s.replace(/[&<>\"']/g,function(c){return '&#'+c.charCodeAt(0)+';'})}"
        + "q.oninput=function(){var v=q.value.toLowerCase(),h=[],n=0;r.innerHTML='';if(v.length<2)return;"
        + "for(var k of['t','m'])for(var x of d[k]){if(x[0].toLowerCase().indexOf(v)<0)continue;"
        + "if(n++<300)h.push('<li><a href=\"'+e(x[1])+'\">'+e(x[0])+'</a> <span class=m>'+(k=='t'?'type':'method')+'</span></li>')}"
        + "r.innerHTML=h.join('')+(n>300?'<li class=m>'+(n-300)+' more</li>':'')}"
        + "</script>";

    public static void Write(Il2CppProgram program, string folder, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var pages = Pages(program, cancellationToken);
        var pageOf = new Dictionary<int, string>();
        foreach (var page in pages)
            foreach (int typeDef in page.Types) pageOf[typeDef] = page.File;

        var types = new List<string[]>();
        var methods = new List<string[]>();
        for (int i = 0; i < pages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"exporting html dump ({i + 1}/{pages.Count})...");
            WritePage(program, pages[i], Path.Combine(folder, pages[i].File), pageOf, types, methods, cancellationToken);
        }
        WriteIndex(program, pages, Path.Combine(folder, "index.html"), types, methods);
    }

    private static List<Page> Pages(Il2CppProgram program, CancellationToken cancellationToken)
    {
        var pages = new List<Page>();
        foreach (var image in program.Images)
        {
            var byNamespace = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
            for (int typeDef = image.FirstType; typeDef < image.FirstType + image.TypeCount && typeDef < program.Types.Length; typeDef++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (program.Types[typeDef].DeclaringIndex >= 0) continue;
                string name = program.Types[typeDef].Namespace;
                if (!byNamespace.TryGetValue(name, out var list)) byNamespace[name] = list = new List<int>();
                AddWithNested(program, typeDef, list);
            }
            foreach (var (name, list) in byNamespace) pages.Add(new Page($"ns{pages.Count}.html", image.Name, name, list));
        }
        return pages;
    }

    private static void AddWithNested(Il2CppProgram program, int typeDef, List<int> list)
    {
        list.Add(typeDef);
        foreach (int nested in program.Types[typeDef].Nested)
            if (nested >= 0 && nested < program.Types.Length) AddWithNested(program, nested, list);
    }

    private static void WritePage(Il2CppProgram program, Page page, string path, Dictionary<int, string> pageOf, List<string[]> types, List<string[]> methods, CancellationToken cancellationToken)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        string title = (page.Namespace.Length > 0 ? page.Namespace : "-") + " - " + page.Assembly;
        writer.Write($"<!DOCTYPE html><html><head>{Style}<title>{HtmlEncode(title)}</title></head><body>");
        writer.Write($"<p><a href=\"index.html\">index</a> <span class=m>/ {HtmlEncode(page.Assembly)}</span></p><h1>{HtmlEncode(page.Namespace.Length > 0 ? page.Namespace : "-")}</h1>");
        foreach (int typeDef in page.Types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = program.Index.TypeFullName(typeDef);
            types.Add([name, $"{page.File}#t{typeDef}"]);
            WriteType(program, writer, page, typeDef, pageOf, methods);
        }
        writer.Write("</body></html>");
    }

    private static void WriteType(Il2CppProgram program, StreamWriter writer, Page page, int typeDef, Dictionary<int, string> pageOf, List<string[]> methods)
    {
        var definition = program.Types[typeDef].Def;
        writer.Write($"<h2 id=\"t{typeDef}\"><span class=m>{Kind(program.Index.KindOf(typeDef))}</span> {HtmlEncode(program.Index.TypeFullName(typeDef))}");
        if (definition.ParentIndex >= 0) writer.Write(" : " + Link(program, program.TypeTable.Get(definition.ParentIndex), program.TypeTable.Name(definition.ParentIndex, full: true), pageOf));
        writer.Write("</h2>");
        WriteFields(program, writer, typeDef, pageOf);
        WriteProperties(program, writer, typeDef, pageOf);
        WriteMethods(program, writer, page, typeDef, pageOf, methods);
    }

    private static void WriteFields(Il2CppProgram program, StreamWriter writer, int typeDef, Dictionary<int, string> pageOf)
    {
        var builder = new StringBuilder();
        int indexInType = 0;
        foreach (int fieldIndex in program.TypeFields(typeDef))
        {
            if (fieldIndex < 0 || fieldIndex >= program.Meta.Fields.Length) break;
            ushort attrs = program.FieldAttributes(fieldIndex);
            bool isStatic = (attrs & 0x10) != 0, isLiteral = (attrs & 0x40) != 0;
            string offset = isLiteral ? "const" : isStatic ? "static" : "";
            if (!isLiteral && program.Meta.Types[typeDef].GenericContainerIndex < 0)
            {
                int value = program.FieldOffset(typeDef, indexInType);
                if (value >= 0 && !isStatic && program.Types[typeDef].IsValueType) value = Math.Max(0, value - 0x10);
                if (value >= 0) offset = (isStatic ? "static " : "") + $"0x{value:X}";
            }
            indexInType++;
            int typeIndex = program.Meta.Fields[fieldIndex].TypeIndex;
            builder.Append($"<tr><td class=m>{offset}</td><td>{Link(program, program.TypeTable.Get(typeIndex), program.TypeTable.Name(typeIndex, full: true), pageOf)}</td><td>{HtmlEncode(program.FieldDisplayName(fieldIndex))}</td></tr>");
        }
        if (builder.Length > 0) writer.Write($"<h3>fields</h3><table>{builder}</table>");
    }

    private static void WriteProperties(Il2CppProgram program, StreamWriter writer, int typeDef, Dictionary<int, string> pageOf)
    {
        var definition = program.Meta.Types[typeDef];
        var builder = new StringBuilder();
        for (int i = 0; i < definition.PropertyCount; i++)
        {
            int propertyIndex = definition.PropertyStart + i;
            if (propertyIndex < 0 || propertyIndex >= program.Meta.Properties.Length) break;
            var property = program.Meta.Properties[propertyIndex];
            var get = MethodAt(program, property.Get < 0 ? -1 : definition.MethodStart + property.Get);
            var set = MethodAt(program, property.Set < 0 ? -1 : definition.MethodStart + property.Set);
            int typeIndex = get is not null ? get.Def.ReturnType : set is { Def.ParameterCount: > 0 } ? LastParameterType(program, set) : -1;
            string type = typeIndex >= 0 ? Link(program, program.TypeTable.Get(typeIndex), program.TypeTable.Name(typeIndex, full: true), pageOf) : "";
            string accessors = (get is not null ? "get; " : "") + (set is not null ? "set; " : "");
            builder.Append($"<tr><td>{type}</td><td>{HtmlEncode(program.Names.Property(propertyIndex))}</td><td class=m>{{ {accessors}}}</td></tr>");
        }
        if (builder.Length > 0) writer.Write($"<h3>properties</h3><table>{builder}</table>");
    }

    private static void WriteMethods(Il2CppProgram program, StreamWriter writer, Page page, int typeDef, Dictionary<int, string> pageOf, List<string[]> methods)
    {
        var builder = new StringBuilder();
        foreach (int methodIndex in program.TypeMethods(typeDef))
        {
            if (MethodAt(program, methodIndex) is not { } method) break;
            string rva = method.Address == 0 ? "" : $"0x{method.Address - program.Image.BaseAddr:X}";
            builder.Append($"<tr id=\"m{methodIndex}\"><td class=m>{rva}</td><td>{Signature(program, method, pageOf)}</td></tr>");
            methods.Add([program.Index.TypeFullName(typeDef) + "." + program.Index.MethodSignature(method, withReturn: false), $"{page.File}#m{methodIndex}"]);
        }
        if (builder.Length > 0) writer.Write($"<h3>methods</h3><table>{builder}</table>");
    }

    private static string Signature(Il2CppProgram program, MethodInfo method, Dictionary<int, string> pageOf)
    {
        var builder = new StringBuilder();
        var definition = method.Def;
        string modifiers = ProgramIndex.Access(definition.Flags) + (method.IsStatic ? " static" : "") + (method.IsAbstract ? " abstract" : method.IsVirtual ? " virtual" : "");
        builder.Append("<span class=m>").Append(HtmlEncode(modifiers.Trim())).Append("</span> ");
        if (!method.IsConstructor) builder.Append(Link(program, program.TypeTable.Get(definition.ReturnType), program.TypeTable.Name(definition.ReturnType), pageOf)).Append(' ');
        builder.Append(HtmlEncode(method.IsConstructor ? program.Types[method.TypeIndex].Name : program.Names.Method(method.Index)));
        var genericParameters = program.MethodGenericParams(method);
        if (genericParameters.Count > 0) builder.Append(HtmlEncode("<" + string.Join(", ", genericParameters) + ">"));
        builder.Append('(');
        for (int i = 0; i < definition.ParameterCount; i++)
        {
            int parameterIndex = definition.ParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= program.Meta.Parameters.Length) break;
            if (i > 0) builder.Append(", ");
            var type = program.TypeTable.Get(program.Meta.Parameters[parameterIndex].TypeIndex);
            ushort attrs = program.ParamAttrs(parameterIndex);
            if (type.ByRef) builder.Append((attrs & 2) != 0 && (attrs & 1) == 0 ? "out " : "ref ");
            builder.Append(Link(program, type, program.TypeTable.BareName(type), pageOf)).Append(' ').Append(HtmlEncode(program.Names.Param(parameterIndex, i)));
        }
        return builder.Append(')').ToString();
    }

    private static string Link(Il2CppProgram program, TypeRef type, string text, Dictionary<int, string> pageOf)
    {
        var target = type;
        while (target.Element is { } element) target = element;
        if (target.TypeDef < 0 || !pageOf.TryGetValue(target.TypeDef, out var file)) return HtmlEncode(text);
        return $"<a href=\"{file}#t{target.TypeDef}\">{HtmlEncode(text)}</a>";
    }

    private static MethodInfo? MethodAt(Il2CppProgram program, int methodIndex) =>
        methodIndex >= 0 && methodIndex < program.Methods.Length ? program.Methods[methodIndex] : null;

    private static int LastParameterType(Il2CppProgram program, MethodInfo method)
    {
        int parameterIndex = method.Def.ParameterStart + method.Def.ParameterCount - 1;
        return parameterIndex >= 0 && parameterIndex < program.Meta.Parameters.Length ? program.Meta.Parameters[parameterIndex].TypeIndex : -1;
    }

    private static void WriteIndex(Il2CppProgram program, List<Page> pages, string path, List<string[]> types, List<string[]> methods)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.Write($"<!DOCTYPE html><html><head>{Style}<title>il2cpp dump</title></head><body>");
        writer.Write($"<h1>il2cpp dump</h1><p class=m>metadata v{program.Meta.Version}, {types.Count:N0} types, {methods.Count:N0} methods</p>");
        writer.Write("<input id=q placeholder=\"search types and methods\" autofocus><ul id=r></ul>");
        string assembly = "";
        foreach (var page in pages)
        {
            if (page.Assembly != assembly)
            {
                if (assembly.Length > 0) writer.Write("</ul>");
                assembly = page.Assembly;
                writer.Write($"<h2>{HtmlEncode(assembly)}</h2><ul>");
            }
            writer.Write($"<li><a href=\"{page.File}\">{HtmlEncode(page.Namespace.Length > 0 ? page.Namespace : "-")}</a> <span class=m>{page.Types.Count}</span></li>");
        }
        if (assembly.Length > 0) writer.Write("</ul>");
        writer.Write("<script type=\"application/json\" id=d>");
        writer.Write(JsonSerializer.Serialize(new Dictionary<string, List<string[]>> { ["t"] = types, ["m"] = methods }));
        writer.Write("</script>");
        writer.Write(Script);
        writer.Write("</body></html>");
    }

    private static string Kind(TypeKind kind) => kind switch
    {
        TypeKind.Struct => "struct",
        TypeKind.Enum => "enum",
        TypeKind.Interface => "interface",
        TypeKind.Delegate => "delegate",
        TypeKind.StaticClass => "static class",
        _ => "class",
    };
}
