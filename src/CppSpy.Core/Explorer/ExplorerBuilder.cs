using System.Globalization;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Explorer;

public static class ExplorerBuilder
{
    public const int PageSize = 1000;
    private static readonly StringComparer Ci = StringComparer.OrdinalIgnoreCase;

    private const int ScriptBucketThreshold = 400;

    public static IReadOnlyList<ExplorerNode> Scripts(Il2CppProgram program)
    {
        return program.Images
            .Where(im => im.TypeCount > 0)
            .OrderBy(im => AssemblyPriority(im.Name)).ThenBy(im => im.Name, Ci)
            .Select(image =>
            {
                var types = Enumerable.Range(image.FirstType, image.TypeCount)
                    .Where(t => IsScript(program, t))
                    .OrderBy(t => program.Types[t].Name, Ci)
                    .ToList();
                return new ExplorerNode
                {
                    Kind = NodeKind.Assembly,
                    Title = image.ShortName,
                    Detail = $"{types.Count:N0} scripts",
                    Count = types.Count,
                    Tag = image,
                    Expanded = AssemblyPriority(image.Name) == 0 && types.Count <= ScriptBucketThreshold,
                    Loader = () => ScriptList(program, types),
                };
            })
            .Where(n => n.Count > 0)
            .ToList();
    }

    private static bool IsScript(Il2CppProgram program, int typeDef) =>
        typeDef < program.Types.Length && program.Types[typeDef].DeclaringIndex < 0 && !IsCompilerGenerated(program.Types[typeDef].Name);

    private static bool IsCompilerGenerated(string name) => name.StartsWith('<') || name.Contains("<>");

    public static IReadOnlyList<int> AllScriptTypeDefs(Il2CppProgram program) =>
        program.Images.SelectMany(im => Enumerable.Range(im.FirstType, im.TypeCount))
            .Where(t => IsScript(program, t))
            .ToList();

    private static IReadOnlyList<ExplorerNode> ScriptList(Il2CppProgram program, List<int> types)
    {
        if (types.Count <= ScriptBucketThreshold) return types.Select(t => ScriptNode(program, t)).ToList();
        return types.GroupBy(t => char.ToUpperInvariant(program.Types[t].Name.FirstOrDefault('#')))
            .OrderBy(g => g.Key)
            .Select(group =>
            {
                var items = group.ToList();
                return new ExplorerNode
                {
                    Kind = NodeKind.Group,
                    Title = group.Key.ToString(),
                    Detail = items.Count.ToString("N0", CultureInfo.InvariantCulture),
                    Count = items.Count,
                    Loader = () => items.Select(t => ScriptNode(program, t)).ToList(),
                };
            })
            .ToList();
    }

    private static ExplorerNode ScriptNode(Il2CppProgram program, int typeDef)
    {
        var type = program.Types[typeDef];
        string name = TypeTable.StripArity(program.Names.Type(typeDef));
        string detail = type.Namespace.Length > 0 ? type.Namespace : "";
        return new ExplorerNode { Kind = NodeKind.Script, Title = name + ".cs", Detail = detail, Tag = new ScriptTag(typeDef) };
    }

    public static IReadOnlyList<ExplorerNode> SearchScripts(Il2CppProgram program, string query, int limit = 500)
    {
        var hits = new List<(int Priority, string Name, int Type)>();
        foreach (var image in program.Images)
        {
            int priority = AssemblyPriority(image.Name);
            for (int typeIndex = image.FirstType; typeIndex < image.FirstType + image.TypeCount && typeIndex < program.Types.Length; typeIndex++)
            {
                var typeInfo = program.Types[typeIndex];
                if (!IsScript(program, typeIndex)) continue;
                if (ScriptMatches(typeInfo.Namespace, typeInfo.Name, query)) hits.Add((priority, typeInfo.Name, typeIndex));
            }
        }
        return hits.OrderBy(h => h.Priority).ThenBy(h => h.Name, Ci).Take(limit).Select(h => ScriptNode(program, h.Type)).ToList();
    }

    internal static bool ScriptMatches(string ns, string name, string query)
    {
        if (name.Contains(query, StringComparison.OrdinalIgnoreCase) || ns.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (query.Length > 3 && query.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && name.Contains(query[..^3], StringComparison.OrdinalIgnoreCase)) return true;
        return ns.Length > 0 && query.Contains('.') && (ns + "." + name).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<ExplorerNode> Types(Il2CppProgram program)
    {
        var index = program.Index;
        return program.Images
            .Where(im => im.TypeCount > 0)
            .OrderBy(im => AssemblyPriority(im.Name)).ThenBy(im => im.Name, Ci)
            .Select(im => AssemblyNode(program, index, im))
            .ToList();
    }

    private static int AssemblyPriority(string name) =>
        name.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase) ? 0
        : name.StartsWith("mscorlib", StringComparison.OrdinalIgnoreCase) || name.StartsWith("System", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Mono", StringComparison.OrdinalIgnoreCase) ? 3
        : name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase) || name.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase) ? 2
        : 1;

    private static ExplorerNode AssemblyNode(Il2CppProgram program, ProgramIndex index, ImageInfo image)
    {
        var topLevel = Enumerable.Range(image.FirstType, image.TypeCount).Where(t => t < program.Types.Length && program.Types[t].DeclaringIndex < 0).ToList();
        return new ExplorerNode
        {
            Kind = NodeKind.Assembly,
            Title = image.ShortName,
            Detail = $"{topLevel.Count:N0} types",
            Count = topLevel.Count,
            Tag = image,
            Expanded = AssemblyPriority(image.Name) == 0,
            Loader = () =>
            {
                var nodes = new List<ExplorerNode>();
                foreach (var group in topLevel.Where(t => program.Types[t].Namespace.Length > 0).GroupBy(t => program.Types[t].Namespace).OrderBy(g => g.Key, Ci))
                {
                    var types = group.ToList();
                    nodes.Add(new ExplorerNode
                    {
                        Kind = NodeKind.Namespace,
                        Title = group.Key,
                        Detail = types.Count.ToString("N0", CultureInfo.InvariantCulture),
                        Count = types.Count,
                        Loader = () => types.OrderBy(t => program.Types[t].Name, Ci).Select(t => TypeNode(program, index, t)).ToList(),
                    });
                }

                nodes.AddRange(topLevel.Where(t => program.Types[t].Namespace.Length == 0).OrderBy(t => program.Types[t].Name, Ci).Select(t => TypeNode(program, index, t)));
                return nodes;
            },
        };
    }

    private static NodeKind KindFor(TypeKind kind) => kind switch
    {
        TypeKind.Interface => NodeKind.Interface,
        TypeKind.Enum => NodeKind.Enum,
        TypeKind.Struct => NodeKind.Struct,
        TypeKind.Delegate => NodeKind.Delegate,
        TypeKind.StaticClass => NodeKind.StaticClass,
        _ => NodeKind.Class,
    };

    public static ExplorerNode TypeNode(Il2CppProgram program, ProgramIndex index, int typeDef)
    {
        var type = program.Types[typeDef];
        bool hasMembers = type.Def.FieldCount + type.Def.MethodCount + type.Def.PropertyCount + type.Def.EventCount + type.Nested.Count > 0;
        string title = program.TypeTable.DefinitionName(typeDef, full: false, withGenericParams: true);

        int dot = LastTopLevelDot(title);
        if (dot >= 0) title = title[(dot + 1)..];
        return new ExplorerNode
        {
            Kind = KindFor(index.KindOf(typeDef)),
            Title = title,
            Tag = new TypeTag(typeDef),
            Loader = hasMembers ? () => Members(program, index, typeDef) : null,
        };
    }

    private static int LastTopLevelDot(string text)
    {
        int depth = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == '>') depth++;
            else if (text[i] == '<') depth--;
            else if (text[i] == '.' && depth == 0) return i;
        }
        return -1;
    }

    private static IReadOnlyList<ExplorerNode> Members(Il2CppProgram program, ProgramIndex index, int typeDef)
    {
        var metadata = program.Meta;
        var typeDefinition = metadata.Types[typeDef];
        var list = new List<ExplorerNode>();

        foreach (int nestedIndex in program.Types[typeDef].Nested.OrderBy(n => program.Types[n].Name, Ci)) list.Add(TypeNode(program, index, nestedIndex));

        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            if (fieldIndex < 0 || fieldIndex >= metadata.Fields.Length) continue;
            var field = metadata.Fields[fieldIndex];
            if (metadata.GetString(field.NameIndex) == "value__") continue;
            list.Add(new ExplorerNode
            {
                Kind = NodeKind.Field,
                Tag = new FieldTag(fieldIndex),
                Title = program.FieldDisplayName(fieldIndex) + " : " + program.TypeTable.Name(field.TypeIndex),
            });
        }

        for (int i = 0; i < typeDefinition.PropertyCount; i++)
        {
            int propertyIndex = typeDefinition.PropertyStart + i;
            if (propertyIndex < 0 || propertyIndex >= metadata.Properties.Length) continue;
            var property = metadata.Properties[propertyIndex];
            int representativeMethod = property.Get >= 0 ? typeDefinition.MethodStart + property.Get : property.Set >= 0 ? typeDefinition.MethodStart + property.Set : -1;
            if (representativeMethod < 0 || representativeMethod >= program.Methods.Length) continue;
            var accessor = program.Methods[representativeMethod].Def;
            int valueParameter = accessor.ParameterStart + accessor.ParameterCount - 1;
            var typeRef = property.Get < 0 && accessor.ParameterCount > 0 && valueParameter < metadata.Parameters.Length ? metadata.Parameters[valueParameter].TypeIndex : accessor.ReturnType;
            list.Add(new ExplorerNode
            {
                Kind = NodeKind.Property,
                Tag = new PropertyTag(propertyIndex, typeDef, representativeMethod),
                Title = program.Names.Property(propertyIndex) + " : " + program.TypeTable.Name(typeRef),
            });
        }

        for (int i = 0; i < typeDefinition.EventCount; i++)
        {
            int eventIndex = typeDefinition.EventStart + i;
            if (eventIndex < 0 || eventIndex >= metadata.Events.Length) continue;
            var eventDefinition = metadata.Events[eventIndex];
            int representativeAccessor = eventDefinition.Add >= 0 ? typeDefinition.MethodStart + eventDefinition.Add : eventDefinition.Remove >= 0 ? typeDefinition.MethodStart + eventDefinition.Remove : -1;
            if (representativeAccessor < 0 || representativeAccessor >= program.Methods.Length) continue;
            list.Add(new ExplorerNode
            {
                Kind = NodeKind.Event,
                Tag = new EventTag(eventIndex, typeDef, representativeAccessor),
                Title = program.Names.Event(eventIndex) + " : " + program.TypeTable.Name(eventDefinition.TypeIndex),
            });
        }

        var methods = Enumerable.Range(typeDefinition.MethodStart, typeDefinition.MethodCount)
            .Where(m => m >= 0 && m < program.Methods.Length && !index.IsAccessor(m))
            .Select(m => program.Methods[m])
            .OrderBy(m => m.IsConstructor ? 0 : 1).ThenBy(m => m.Name, Ci).ThenBy(m => m.Def.ParameterCount);
        foreach (var method in methods)
        {
            list.Add(new ExplorerNode
            {
                Kind = method.IsConstructor ? NodeKind.Constructor : NodeKind.Method,
                Tag = new MethodTag(method.Index),
                Title = index.MethodSignature(method, withReturn: false) + (method.IsConstructor ? "" : " : " + program.TypeTable.Name(method.Def.ReturnType)),
                Detail = method.Address != 0 ? method.Address.ToString("X8") : null,
            });
        }
        return list;
    }

    public static IReadOnlyList<ExplorerNode> Functions(BinaryImage image)
    {
        var program = image.Il2Cpp;
        var managed = new List<Function>();
        var generic = new List<Function>();
        var named = new List<Function>();
        var unnamed = new List<Function>();
        var plt = new List<Function>();
        foreach (var function in image.Functions)
        {
            if (function.Il2CppMethod >= 0) managed.Add(function);
            else if (function.Il2CppGeneric >= 0) generic.Add(function);
            else if (function.IsPlt) plt.Add(function);
            else if (Naming.NativeNames.IsUnnamed(function.Name) && function.UserName is null) unnamed.Add(function);
            else named.Add(function);
        }

        var roots = new List<ExplorerNode>();
        if (program is not null && managed.Count > 0)
            roots.Add(Group(NodeKind.Group, "Managed methods", managed.Count, expanded: true, () => ManagedByAssembly(program, managed)));
        if (program is not null && generic.Count > 0)
            roots.Add(Group(NodeKind.Group, "Generic instantiations", generic.Count, false, () => GenericByType(program, generic)));
        if (named.Count > 0)
            roots.Add(Group(NodeKind.Group, program is null ? "Named functions" : "Runtime & exported functions", named.Count, program is null, () => ByNamespaceOrLetter(named)));
        if (unnamed.Count > 0)
            roots.Add(Group(NodeKind.Group, "Unnamed functions", unnamed.Count, false, () => AddressPages(unnamed)));
        if (plt.Count > 0)
            roots.Add(Group(NodeKind.Group, "Imports (PLT stubs)", plt.Count, false, () => plt.Select(FunctionLeaf).ToList()));
        return roots;
    }

    private static ExplorerNode Group(NodeKind kind, string title, int count, bool expanded, Func<IReadOnlyList<ExplorerNode>> loader) => new()
    {
        Kind = kind,
        Title = title,
        Count = count,
        Detail = count.ToString("N0", CultureInfo.InvariantCulture),
        Expanded = expanded,
        Loader = loader,
    };

    public static ExplorerNode FunctionLeaf(Function function) => new()
    {
        Kind = function.IsPlt ? NodeKind.PltStub : NodeKind.Function,
        Title = function.DisplayName,
        Detail = function.Addr.ToString("X8"),
        Tag = function,
    };

    private static ExplorerNode ManagedLeaf(Il2CppProgram program, Function function)
    {
        var method = program.Methods[function.Il2CppMethod];
        return new ExplorerNode
        {
            Kind = method.IsConstructor ? NodeKind.Constructor : NodeKind.Method,
            Title = program.Index.MethodSignature(method, withReturn: false),
            Detail = function.Addr.ToString("X8"),
            Tag = function,
        };
    }

    private static IReadOnlyList<ExplorerNode> ManagedByAssembly(Il2CppProgram program, List<Function> managed)
    {
        return managed.GroupBy(f => program.Types[program.Methods[f.Il2CppMethod].TypeIndex].ImageIndex)
            .Select(g => (Image: g.Key >= 0 ? program.Images[g.Key] : null, Items: g.ToList()))
            .OrderBy(x => x.Image is null ? 9 : AssemblyPriority(x.Image.Name)).ThenBy(x => x.Image?.Name, Ci)
            .Select(entry => Group(NodeKind.Assembly, entry.Image?.ShortName ?? "(unknown)", entry.Items.Count, entry.Image is not null && AssemblyPriority(entry.Image.Name) == 0,
                () => ManagedByNamespace(program, entry.Items)))
            .ToList();
    }

    private static IReadOnlyList<ExplorerNode> ManagedByNamespace(Il2CppProgram program, List<Function> items)
    {
        var nodes = new List<ExplorerNode>();
        foreach (var group in items.GroupBy(f => program.Types[program.Methods[f.Il2CppMethod].TypeIndex].Namespace).OrderBy(g => g.Key, Ci))
        {
            var list = group.ToList();
            if (group.Key.Length == 0) nodes.AddRange(ManagedByType(program, list));
            else nodes.Add(Group(NodeKind.Namespace, group.Key, list.Count, false, () => ManagedByType(program, list)));
        }
        return nodes;
    }

    private static IReadOnlyList<ExplorerNode> ManagedByType(Il2CppProgram program, List<Function> items) =>
        items.GroupBy(f => program.Methods[f.Il2CppMethod].TypeIndex)
            .OrderBy(g => program.Types[g.Key].Name, Ci)
            .Select(group =>
            {
                var list = group.OrderBy(f => f.Addr).ToList();
                return new ExplorerNode
                {
                    Kind = KindFor(program.Index.KindOf(group.Key)),
                    Count = list.Count,
                    Detail = list.Count.ToString("N0", CultureInfo.InvariantCulture),
                    Title = program.TypeTable.DefinitionName(group.Key, full: false, withGenericParams: true),
                    Tag = new TypeTag(group.Key),
                    Loader = () => list.Select(f => ManagedLeaf(program, f)).ToList(),
                };
            }).ToList();

    private static IReadOnlyList<ExplorerNode> GenericByType(Il2CppProgram program, List<Function> items) =>
        items.GroupBy(f => program.Methods[program.GenericMethods[f.Il2CppGeneric].MethodDefIndex].TypeIndex)
            .OrderBy(g => program.TypeFullName(g.Key), Ci)
            .Select(group =>
            {
                var list = group.OrderBy(f => f.DisplayName, Ci).ToList();
                return new ExplorerNode
                {
                    Kind = KindFor(program.Index.KindOf(group.Key)),
                    Count = list.Count,
                    Detail = list.Count.ToString("N0", CultureInfo.InvariantCulture),
                    Title = program.TypeFullName(group.Key),
                    Tag = new TypeTag(group.Key),
                    Loader = () => PagedLeaves(list.Select(FunctionLeaf).ToList()),
                };
            }).ToList();

    private static string TypeFullName(this Il2CppProgram program, int typeDef) => program.Index.TypeFullName(typeDef);

    private static IReadOnlyList<ExplorerNode> ByNamespaceOrLetter(List<Function> items)
    {
        string KeyOf(Function function)
        {
            string name = function.DisplayName;
            int separator = name.IndexOf("::", StringComparison.Ordinal);
            if (separator > 0 && !name.StartsWith('<')) return name[..separator];
            if (name.StartsWith("il2cpp_", StringComparison.Ordinal)) return "il2cpp API";
            return name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?";
        }
        return items.GroupBy(KeyOf).OrderBy(group => group.Key, Ci).Select(g =>
        {
            var list = g.OrderBy(f => f.DisplayName, Ci).ToList();
            return Group(NodeKind.Namespace, g.Key, list.Count, false, () => PagedLeaves(list.Select(FunctionLeaf).ToList()));
        }).ToList();
    }

    private static IReadOnlyList<ExplorerNode> AddressPages(List<Function> items)
    {
        var sorted = items.OrderBy(f => f.Addr).ToList();
        var pages = new List<ExplorerNode>();
        for (int i = 0; i < sorted.Count; i += PageSize)
        {
            var slice = sorted.GetRange(i, Math.Min(PageSize, sorted.Count - i));
            pages.Add(new ExplorerNode
            {
                Kind = NodeKind.Page,
                Title = $"{slice[0].Addr:X8} - {slice[^1].Addr:X8}",
                Count = slice.Count,
                Detail = slice.Count.ToString("N0", CultureInfo.InvariantCulture),
                Loader = () => slice.Select(FunctionLeaf).ToList(),
            });
        }
        return pages;
    }

    public static IReadOnlyList<ExplorerNode> PagedLeaves(IReadOnlyList<ExplorerNode> leaves)
    {
        if (leaves.Count <= PageSize) return leaves;
        var pages = new List<ExplorerNode>();
        for (int i = 0; i < leaves.Count; i += PageSize)
        {
            int count = Math.Min(PageSize, leaves.Count - i);
            var slice = leaves.Skip(i).Take(count).ToList();
            pages.Add(new ExplorerNode
            {
                Kind = NodeKind.Page,
                Title = $"{Shorten(slice[0].Title)} ... {Shorten(slice[^1].Title)}",
                Count = count,
                Detail = count.ToString("N0", CultureInfo.InvariantCulture),
                Loader = () => slice,
            });
        }
        return pages;
    }

    private static string Shorten(string text) => text.Length <= 28 ? text : text[..28] + "…";

    public static IReadOnlyList<ExplorerNode> Strings(BinaryImage image)
    {
        var roots = new List<ExplorerNode>();
        var program = image.Il2Cpp;
        if (program is not null && program.Meta.StringLiterals.Length > 0)
        {
            int count = program.Meta.StringLiterals.Length;
            roots.Add(Group(NodeKind.Group, "Managed string literals", count, true, () => Pages(count, index => new ExplorerNode
            {
                Kind = NodeKind.Literal,
                Title = Preview(program.Meta.GetStringLiteral(index)),
                Tag = new LiteralTag(index),
            })));
        }
        if (image.Strings.Count > 0)
        {
            var strings = image.Strings;
            roots.Add(Group(NodeKind.Group, "Binary strings", strings.Count, program is null, () => Pages(strings.Count, i => StringLeaf(strings[i]))));
        }
        return roots;
    }

    public static ExplorerNode StringLeaf(DetectedString detectedString) => new()
    {
        Kind = NodeKind.String,
        Title = Preview(detectedString.Text),
        Detail = detectedString.Addr.ToString("X8"),
        Tag = detectedString,
    };

    private static string SecretText(Il2CppProgram? program, Analysis.SecretFinding finding) => finding.Tag switch
    {
        LiteralTag literalTag when program is not null => program.Meta.GetStringLiteral(literalTag.Index),
        DetectedString detectedString => detectedString.Text,
        _ => "",
    };

    private static ExplorerNode SecretLeaf(Il2CppProgram? program, Analysis.SecretFinding finding) => new()
    {
        Kind = NodeKind.Secret,
        Title = finding.Category,
        Detail = Preview(SecretText(program, finding), 80),
        Tag = finding.Tag,
    };

    public static IReadOnlyList<ExplorerNode> Hooks(IReadOnlyList<Analysis.HookRecord> hooks, string? query = null)
    {
        var nodes = new List<ExplorerNode>();
        foreach (var hook in hooks)
        {
            string detail = $"{hook.Kind.ToString().ToLowerInvariant()}{(hook.Disabled ? " (off)" : "")}  {Preview(hook.Detail, 80)}";
            if (!string.IsNullOrEmpty(query) && !hook.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !detail.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            nodes.Add(new ExplorerNode { Kind = NodeKind.Hook, Title = hook.Name, Tag = new HookTag(hook.Id, hook.Disabled), Detail = detail });
        }
        return nodes;
    }

    public static IReadOnlyList<ExplorerNode> Secrets(BinaryImage image, IReadOnlyList<Analysis.SecretFinding> findings)
    {
        var program = image.Il2Cpp;
        var high = findings.Where(f => f.Severity == Analysis.SecretSeverity.High).ToList();
        var medium = findings.Where(f => f.Severity == Analysis.SecretSeverity.Medium).ToList();

        var roots = new List<ExplorerNode>();
        if (high.Count > 0) roots.Add(Group(NodeKind.Group, "Likely secrets", high.Count, true, () => high.Select(f => SecretLeaf(program, f)).ToList()));
        if (medium.Count > 0) roots.Add(Group(NodeKind.Group, "Worth a look", medium.Count, high.Count == 0, () => medium.Select(f => SecretLeaf(program, f)).ToList()));
        return roots;
    }

    public static IReadOnlyList<ExplorerNode> SearchSecrets(BinaryImage image, IReadOnlyList<Analysis.SecretFinding> findings, string query)
    {
        query = query.Trim();
        if (query.Length == 0) return Array.Empty<ExplorerNode>();
        var program = image.Il2Cpp;
        return findings
            .Where(f => f.Category.Contains(query, StringComparison.OrdinalIgnoreCase) || SecretText(program, f).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(f => SecretLeaf(program, f))
            .ToList();
    }

    private static IReadOnlyList<ExplorerNode> Pages(int total, Func<int, ExplorerNode> make)
    {
        if (total <= PageSize) return Enumerable.Range(0, total).Select(make).ToList();
        var pages = new List<ExplorerNode>();
        for (int i = 0; i < total; i += PageSize)
        {
            int start = i, count = Math.Min(PageSize, total - i);
            pages.Add(new ExplorerNode
            {
                Kind = NodeKind.Page,
                Title = $"{start:N0} - {start + count - 1:N0}",
                Count = count,
                Detail = count.ToString("N0", CultureInfo.InvariantCulture),
                Loader = () => Enumerable.Range(start, count).Select(make).ToList(),
            });
        }
        return pages;
    }

    public static string Preview(string text, int max = 100)
    {
        string escaped = text.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        return escaped.Length <= max ? escaped : escaped[..max] + "…";
    }

    public static IReadOnlyList<ExplorerNode> Binary(BinaryImage image, IReadOnlyList<Bookmark>? bookmarks = null)
    {
        var roots = new List<ExplorerNode>();
        var sections = image.Sections.Where(s => s.Name.Length > 0).ToList();
        roots.Add(Group(NodeKind.Group, "Sections", sections.Count, true, () => sections.Select(section => new ExplorerNode
        {
            Kind = NodeKind.Section,
            Title = section.Name,
            Tag = section,
            Detail = $"{section.Addr:X8}  {section.Size:X}  {section.Flags}",
        }).ToList()));
        roots.Add(Group(NodeKind.Group, "Segments", image.Segments.Count, false, () => image.Segments.Select(segment => new ExplorerNode
        {
            Kind = NodeKind.Segment,
            Title = segment.Type,
            Tag = segment,
            Detail = $"{segment.Addr:X8}  {segment.MemSize:X}  {segment.Flags}",
        }).ToList()));
        roots.Add(Group(NodeKind.Group, "Imports", image.Imports.Count, false, () => PagedLeaves(image.Imports.Select(import => new ExplorerNode
        {
            Kind = NodeKind.Import,
            Title = import.DisplayName,
            Tag = import,
            Detail = import.Library,
        }).ToList())));
        roots.Add(Group(NodeKind.Group, "Exports", image.Exports.Count, false, () => PagedLeaves(image.Exports.Select(export => new ExplorerNode
        {
            Kind = NodeKind.Export,
            Title = export.DisplayName,
            Tag = export,
            Detail = export.Addr.ToString("X8"),
        }).ToList())));
        if (image.Libraries.Count > 0)
            roots.Add(Group(NodeKind.Group, "Libraries", image.Libraries.Count, false, () => image.Libraries.Select(l => new ExplorerNode { Kind = NodeKind.Library, Title = l }).ToList()));

        var signatures = Analysis.JniDetector.SignatureStrings(image);
        if (image.JniEntries.Count > 0 || signatures.Count > 0)
            roots.Add(Group(NodeKind.Group, "JNI", image.JniEntries.Count + signatures.Count, false, () =>
                image.JniEntries.Select(e => new ExplorerNode { Kind = NodeKind.Jni, Title = e.Description, Tag = e, Detail = e.Addr.ToString("X8") })
                    .Concat(signatures.Select(s => new ExplorerNode { Kind = NodeKind.String, Title = "sig: " + s.Text, Tag = s, Detail = s.Addr.ToString("X8") })).ToList()));

        if (bookmarks is { Count: > 0 })
            roots.Add(Group(NodeKind.Group, "Bookmarks", bookmarks.Count, true, () => bookmarks.Select(bookmark => new ExplorerNode
            {
                Kind = NodeKind.Bookmark,
                Title = bookmark.Label,
                Tag = bookmark,
                Detail = bookmark.Addr.ToString("X8"),
            }).ToList()));
        if (image.Patches.Count > 0)
            roots.Add(Group(NodeKind.Group, "Patches", image.Patches.Count, true, () => image.Patches.Select(patch => new ExplorerNode
            {
                Kind = NodeKind.Patch,
                Title = $"{patch.Replacement.Length} byte(s) at file offset 0x{patch.Offset:X}",
                Tag = patch,
                Detail = (image.OffsetToVaddr((ulong)patch.Offset) ?? 0).ToString("X8"),
            }).ToList()));
        return roots;
    }

    public static IReadOnlyList<ExplorerNode> SearchTypes(Il2CppProgram program, string query, int limit = 500)
    {
        var results = new List<ExplorerNode>();
        query = query.Trim();
        if (query.Length == 0) return results;
        var index = program.Index;
        var metadata = program.Meta;

        for (int typeIndex = 0; typeIndex < program.Types.Length && results.Count < limit; typeIndex++)
            if (index.TypeFullName(typeIndex).Contains(query, StringComparison.OrdinalIgnoreCase))
                results.Add(TypeLeaf(program, typeIndex));

        bool hexQuery = query.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        int budget = limit * 2;
        for (int methodIndex = 0; methodIndex < program.Methods.Length && results.Count < budget; methodIndex++)
        {
            var methodInfo = program.Methods[methodIndex];
            bool hit = methodInfo.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                       (query.Contains('.') && (index.TypeFullName(methodInfo.TypeIndex) + "." + methodInfo.Name).Contains(query, StringComparison.OrdinalIgnoreCase));
            bool byAddress = hexQuery && methodInfo.Address != 0 && AddressMatches(methodInfo.Address, query);
            if (byAddress) { results.Add(MethodLeaf(program, methodIndex)); continue; }
            if (!hit || index.IsAccessor(methodIndex) && !methodInfo.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            results.Add(MethodLeaf(program, methodIndex));
        }

        budget = limit * 3;
        for (int fieldIndex = 0; fieldIndex < metadata.Fields.Length && results.Count < budget; fieldIndex++)
        {
            if (query.Contains('.'))
            {
                if (FieldLeaf(program, fieldIndex) is { } dotted && dotted.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) results.Add(dotted);
                continue;
            }
            string name = metadata.GetString(metadata.Fields[fieldIndex].NameIndex);
            if (!name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            var field = FieldLeaf(program, fieldIndex);
            if (field is not null) results.Add(field);
        }
        return results;
    }

    internal static ExplorerNode TypeLeaf(Il2CppProgram program, int typeIndex) => new()
    {
        Kind = KindFor(program.Index.KindOf(typeIndex)),
        Title = program.Index.TypeFullName(typeIndex),
        Tag = new TypeTag(typeIndex),
        Detail = program.Images.ElementAtOrDefault(program.Types[typeIndex].ImageIndex)?.ShortName,
    };

    internal static ExplorerNode MethodLeaf(Il2CppProgram program, int methodIndex)
    {
        var index = program.Index;
        var methodInfo = program.Methods[methodIndex];
        return new ExplorerNode
        {
            Kind = methodInfo.IsConstructor ? NodeKind.Constructor : NodeKind.Method,
            Tag = new MethodTag(methodIndex),
            Title = index.TypeFullName(methodInfo.TypeIndex) + "." + index.MethodSignature(methodInfo, withReturn: false),
            Detail = methodInfo.Address != 0 ? methodInfo.Address.ToString("X8") : null,
        };
    }

    internal static ExplorerNode? FieldLeaf(Il2CppProgram program, int fieldIndex)
    {
        int owner = program.Index.FieldOwner(fieldIndex);
        if (owner < 0) return null;
        return new ExplorerNode { Kind = NodeKind.Field, Tag = new FieldTag(fieldIndex), Title = program.Index.TypeFullName(owner) + "." + program.FieldDisplayName(fieldIndex) };
    }

    public static IReadOnlyList<ExplorerNode> SearchFunctions(BinaryImage image, string query, int limit = 1000)
    {
        query = query.Trim();
        var results = new List<ExplorerNode>();
        if (query.Length == 0) return results;
        foreach (var function in image.Functions)
        {
            if (FunctionMatches(function, query))
            {
                results.Add(FunctionLeaf(function));
                if (results.Count >= limit) break;
            }
        }
        return results;
    }

    internal static bool FunctionMatches(Function function, string query) =>
        function.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) || function.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        function.Demangled?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
        function.Aliases.Exists(alias => alias.Contains(query, StringComparison.OrdinalIgnoreCase)) || AddressMatches(function.Addr, query);

    internal static bool AddressMatches(ulong address, string query)
    {
        if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) query = query[2..];
        return query.Length > 0 && address.ToString("X8").Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<ExplorerNode> SearchStrings(BinaryImage image, string query, int limit = 1000)
    {
        query = query.Trim();
        var literals = new List<ExplorerNode>();
        var strings = new List<ExplorerNode>();
        if (query.Length == 0) return literals;
        var program = image.Il2Cpp;
        if (program is not null)
            for (int i = 0; i < program.Meta.StringLiterals.Length && literals.Count < limit; i++)
            {
                string literalText = program.Meta.GetStringLiteral(i);
                if (literalText.Contains(query, StringComparison.OrdinalIgnoreCase))
                    literals.Add(new ExplorerNode { Kind = NodeKind.Literal, Title = Preview(literalText), Tag = new LiteralTag(i) });
            }
        foreach (var detectedString in image.Strings)
        {
            if (strings.Count >= limit) break;
            if (detectedString.Text.Contains(query, StringComparison.OrdinalIgnoreCase)) strings.Add(StringLeaf(detectedString));
        }
        return Share(literals, strings, limit);
    }

    internal static IReadOnlyList<ExplorerNode> Share(IReadOnlyList<ExplorerNode> first, IReadOnlyList<ExplorerNode> second, int limit)
    {
        int firstCount = Math.Min(first.Count, Math.Max(limit / 2, limit - second.Count));
        int secondCount = Math.Min(second.Count, limit - firstCount);
        return [.. first.Take(firstCount), .. second.Take(secondCount)];
    }
}
