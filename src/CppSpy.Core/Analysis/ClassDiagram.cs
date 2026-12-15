using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class ClassDiagram
{
    public const int MaxTypes = 250;
    public const int MaxMembers = 25;

    private sealed record Node(int TypeDef, string Id, string Name, TypeKind Kind, bool IsAbstract, List<string> Fields, List<string> Methods, int Hidden);

    private enum EdgeKind { Inherits, Implements, Field }

    private sealed record Edge(int From, int To, EdgeKind Kind, string Label);

    private sealed record Model(string Title, List<Node> Nodes, List<Edge> Edges);

    public static IReadOnlyList<string> Namespaces(Il2CppProgram program)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in program.Types)
            if (type.DeclaringIndex < 0 && type.Name != "<Module>") names.Add(type.Namespace);
        return names.ToList();
    }

    public static string Mermaid(Il2CppProgram program, string? namespaceName, CancellationToken cancellationToken = default)
    {
        var model = Build(program, namespaceName, cancellationToken);
        var builder = new StringBuilder();
        builder.AppendLine("---");
        builder.AppendLine($"title: \"{model.Title.Replace("\"", "'")}\"");
        builder.AppendLine("---");
        builder.AppendLine("classDiagram");
        foreach (var node in model.Nodes)
        {
            builder.AppendLine($"  class {node.Id}[\"{MermaidText(node.Name)}\"] {{");
            if (Stereotype(node) is { } stereotype) builder.AppendLine($"    <<{stereotype}>>");
            foreach (string field in node.Fields) builder.AppendLine("    " + MermaidText(field));
            foreach (string method in node.Methods) builder.AppendLine("    " + MermaidText(method));
            if (node.Hidden > 0) builder.AppendLine($"    {node.Hidden} more members");
            builder.AppendLine("  }");
        }
        var ids = model.Nodes.ToDictionary(n => n.TypeDef, n => n.Id);
        foreach (var edge in model.Edges)
        {
            string line = edge.Kind switch
            {
                EdgeKind.Inherits => $"  {ids[edge.To]} <|-- {ids[edge.From]}",
                EdgeKind.Implements => $"  {ids[edge.To]} <|.. {ids[edge.From]}",
                _ => $"  {ids[edge.From]} --> {ids[edge.To]} : {MermaidText(edge.Label)}",
            };
            builder.AppendLine(line);
        }
        return builder.ToString();
    }

    public static string Dot(Il2CppProgram program, string? namespaceName, CancellationToken cancellationToken = default)
    {
        var model = Build(program, namespaceName, cancellationToken);
        var builder = new StringBuilder();
        builder.AppendLine("digraph ClassDiagram {");
        builder.AppendLine($"  label=\"{Escape(model.Title)}\"; labelloc=t;");
        builder.AppendLine("  rankdir=BT; node [shape=record, fontname=\"Consolas\", fontsize=10]; edge [fontname=\"Consolas\", fontsize=9];");
        foreach (var node in model.Nodes)
        {
            string title = (Stereotype(node) is { } stereotype ? Record($"<<{stereotype}>>") + "\\n" : "") + Record(node.Name);
            string fields = string.Concat(node.Fields.Select(f => Record(f) + "\\l"));
            string methods = string.Concat(node.Methods.Select(m => Record(m) + "\\l"));
            if (node.Hidden > 0) methods += $"{node.Hidden} more members\\l";
            builder.AppendLine($"  {node.Id} [label=\"{{{title}|{fields}|{methods}}}\"];");
        }
        var ids = model.Nodes.ToDictionary(n => n.TypeDef, n => n.Id);
        foreach (var edge in model.Edges)
        {
            string style = edge.Kind switch
            {
                EdgeKind.Inherits => "arrowhead=empty",
                EdgeKind.Implements => "arrowhead=empty, style=dashed",
                _ => $"arrowhead=vee, style=dotted, label=\"{Escape(edge.Label)}\"",
            };
            builder.AppendLine($"  {ids[edge.From]} -> {ids[edge.To]} [{style}];");
        }
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static Model Build(Il2CppProgram program, string? namespaceName, CancellationToken cancellationToken)
    {
        var selected = new List<int>();
        int total = 0;
        for (int typeDef = 0; typeDef < program.Types.Length && typeDef < program.Meta.Types.Length; typeDef++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var type = program.Types[typeDef];
            if (type.Name == "<Module>" || (namespaceName is not null && type.Namespace != namespaceName)) continue;
            total++;
            if (selected.Count < MaxTypes) selected.Add(typeDef);
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<Node>(selected.Count);
        foreach (int typeDef in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nodes.Add(MakeNode(program, typeDef, used));
        }

        var members = selected.ToHashSet();
        var edges = new List<Edge>();
        foreach (int typeDef in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddEdges(program, typeDef, members, edges);
        }

        string title = namespaceName is null ? "all namespaces" : namespaceName.Length == 0 ? "global namespace" : namespaceName;
        if (total > selected.Count) title += $" (showing {selected.Count:N0} of {total:N0} types)";
        return new Model(title, nodes, edges);
    }

    private static Node MakeNode(Il2CppProgram program, int typeDef, HashSet<string> used)
    {
        var type = program.Types[typeDef];
        string name = program.Index.TypeFullName(typeDef);
        string id = Identifier(name);
        if (!used.Add(id))
        {
            id = $"{id}_{typeDef}";
            used.Add(id);
        }
        var kind = program.Index.KindOf(typeDef);
        var fields = new List<string>();
        foreach (int fieldIndex in program.TypeFields(typeDef))
        {
            if (fieldIndex < 0 || fieldIndex >= program.Meta.Fields.Length) break;
            string fieldName = program.FieldDisplayName(fieldIndex);
            if (kind == TypeKind.Enum && fieldName == "value__") continue;
            ushort attrs = program.FieldAttributes(fieldIndex);
            string text = $"{Visibility(attrs)}{program.TypeTable.Name(program.Meta.Fields[fieldIndex].TypeIndex)} {fieldName}";
            fields.Add((attrs & 0x10) != 0 ? text + "$" : text);
        }
        var methods = new List<string>();
        foreach (int methodIndex in program.TypeMethods(typeDef))
        {
            if (methodIndex < 0 || methodIndex >= program.Methods.Length) break;
            if (program.Methods[methodIndex] is not { } method || method.Name == ".cctor") continue;
            string text = $"{Visibility(method.Def.Flags)}{program.Index.MethodSignature(method, withReturn: false)} {program.TypeTable.Name(method.Def.ReturnType)}";
            methods.Add(method.IsStatic ? text + "$" : method.IsAbstract ? text + "*" : text);
        }
        int keptFields = Math.Min(fields.Count, MaxMembers);
        int keptMethods = Math.Min(methods.Count, MaxMembers - keptFields);
        int hidden = fields.Count + methods.Count - keptFields - keptMethods;
        return new Node(typeDef, id, name, kind, type.IsAbstract, fields.Take(keptFields).ToList(), methods.Take(keptMethods).ToList(), hidden);
    }

    private static void AddEdges(Il2CppProgram program, int typeDef, HashSet<int> members, List<Edge> edges)
    {
        var definition = program.Meta.Types[typeDef];
        if (DefinitionOf(program, definition.ParentIndex) is var parent && members.Contains(parent) && parent != typeDef)
            edges.Add(new Edge(typeDef, parent, EdgeKind.Inherits, ""));
        for (int k = 0; k < definition.InterfacesCount; k++)
        {
            int slot = definition.InterfacesStart + k;
            if (slot < 0 || slot >= program.Meta.Interfaces.Length) continue;
            int iface = DefinitionOf(program, program.Meta.Interfaces[slot]);
            if (members.Contains(iface) && iface != typeDef) edges.Add(new Edge(typeDef, iface, EdgeKind.Implements, ""));
        }
        var labels = new SortedDictionary<int, List<string>>();
        foreach (int fieldIndex in program.TypeFields(typeDef))
        {
            if (fieldIndex < 0 || fieldIndex >= program.Meta.Fields.Length) break;
            var targets = new HashSet<int>();
            Collect(program.TypeTable.Get(program.Meta.Fields[fieldIndex].TypeIndex), targets, 0);
            foreach (int target in targets)
            {
                if (target == typeDef || !members.Contains(target)) continue;
                if (!labels.TryGetValue(target, out var names)) labels[target] = names = new List<string>();
                names.Add(program.FieldDisplayName(fieldIndex));
            }
        }
        foreach (var (target, names) in labels) edges.Add(new Edge(typeDef, target, EdgeKind.Field, string.Join(", ", names)));
    }

    private static void Collect(TypeRef type, HashSet<int> targets, int depth)
    {
        if (depth > 8) return;
        if (type.Code is Et.Class or Et.ValueType or Et.GenericInst && type.TypeDef >= 0) targets.Add(type.TypeDef);
        if (type.Element is { } element) Collect(element, targets, depth + 1);
        foreach (var argument in type.Args) Collect(argument, targets, depth + 1);
    }

    private static int DefinitionOf(Il2CppProgram program, int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= program.TypeTable.Count) return -1;
        var type = program.TypeTable.Get(typeIndex);
        return type.Code is Et.Class or Et.ValueType or Et.GenericInst ? type.TypeDef : -1;
    }

    private static string? Stereotype(Node node) => node.Kind switch
    {
        TypeKind.Interface => "interface",
        TypeKind.Struct => "struct",
        TypeKind.Enum => "enumeration",
        TypeKind.Delegate => "delegate",
        TypeKind.StaticClass => "static",
        _ => node.IsAbstract ? "abstract" : null,
    };

    private static string Visibility(ushort flags) => (flags & 7) switch
    {
        6 => "+",
        1 => "-",
        2 or 4 or 5 => "#",
        3 => "~",
        _ => "",
    };

    private static string Identifier(string name)
    {
        var builder = new StringBuilder(name.Length + 1);
        foreach (char c in name) builder.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');
        if (builder.Length == 0 || char.IsAsciiDigit(builder[0])) builder.Insert(0, 'T');
        return builder.ToString();
    }

    private static string MermaidText(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            switch (c)
            {
                case '<' or '>': builder.Append('~'); break;
                case '"' or '{' or '}' or '`' or ';' or '\r' or '\n': builder.Append('_'); break;
                default: builder.Append(c); break;
            }
        }
        return builder.ToString();
    }

    private static string Record(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is '\r' or '\n') continue;
            if (c is '\\' or '"' or '{' or '}' or '|' or '<' or '>') builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
