using System.Text;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

internal static class ForEachFixture
{
    public const int GetEnumerator = 0, MoveNext = 1, Dispose = 2, Consume = 3, Other = 4;
    public const int CurrentField = 0;

    public const int ObjectTypeIndex = 5;

    public static LoweringContext Context(IrFunction function)
    {
        var program = Program();
        var method = program.Methods[Consume];
        var signature = new MethodSig { MethodIndex = Consume, Name = method.Name, DeclaringType = 0, IsStatic = true, Return = new TypeRef { Code = Et.Void }, Params = Array.Empty<ParamSig>() };
        return new LoweringContext { Env = new DecompilerEnvironment(program), Fn = function, Method = method, Sig = signature };
    }

    public static Var Local(string name) => new(RegClass.Int, 0, 1) { Name = name };

    public static Block Block(IrFunction function, ulong address, HandlerKind handler = HandlerKind.None)
    {
        var block = new Block(address) { Handler = handler, Index = function.Blocks.Count };
        function.Blocks.Add(block);
        return block;
    }

    public static void Add(Block block, Stmt statement)
    {
        statement.Block = block;
        statement.Addr = block.Addr;
        block.Stmts.Add(statement);
    }

    public static CallExpr Call(int methodIndex, params Expr[] arguments) => new(new ManagedTarget(methodIndex), arguments.ToList());

    public static CallExpr Native(ulong address, params Expr[] arguments) => new(new DirectTarget(address), arguments.ToList());

    public static Intrinsic Exception() => new(Lifter.ExceptionName, new List<Expr>());

    public static Intrinsic Selector() => new(Lifter.SelectorName, new List<Expr>());

    private static Il2CppProgram Program()
    {
        var strings = new MemoryStream();
        int Add(string text)
        {
            int offset = (int)strings.Length;
            strings.Write(Encoding.UTF8.GetBytes(text + "\0"));
            return offset;
        }
        int imageName = Add("Assembly-CSharp.dll");
        int typeName = Add("Enumerator");
        int namespaceName = Add("Game");
        string[] names = ["GetEnumerator", "MoveNext", "Dispose", "Consume", "Other"];
        int[] nameOffsets = names.Select(Add).ToArray();
        int current = Add("_current");
        int objectName = Add("Object");
        int systemName = Add("System");
        int literals = (int)strings.Length;
        var data = strings.ToArray();

        var methods = nameOffsets.Select((offset, i) => new MethodDef(offset, 0, -1, 0, 0, -1, 0x06000001u + (uint)i, 0, 0, 0xFFFF, 0)).ToArray();
        var type = new TypeDef(typeName, namespaceName, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, (ushort)methods.Length, 0, 1, 0, 0, 0, 0, 0, 0, 0x02000001);
        var objectType = new TypeDef(objectName, systemName, ObjectTypeIndex, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x02000002);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = data,
            StringOffset = 0,
            StringSize = literals,
            StringLiteralDataOffset = literals,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = [type, objectType],
            Methods = methods,
            Fields = [new FieldDef(current, 0, 0x04000001)],
            Parameters = [],
            Properties = [],
            Events = [],
            GenericContainers = [],
            GenericParams = [],
            GenericConstraints = [],
            NestedTypes = [],
            Interfaces = [],
            VtableMethods = [],
            InterfaceOffsets = [],
            Images = [new ImageDef(imageName, 0, 0, 1, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [],
            FieldRefs = [],
        };
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            BaseAddr = 0x10000,
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = new byte[0x10],
        };
        var registration = new Il2CppRegistration { Modules = [] };
        var reader = new PtrReader(image);
        var program = new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = 1 }],
            Types = [new TypeInfo { Index = 0, RawName = "Enumerator", Namespace = "Game", ImageIndex = 0, Def = type }],
            Methods = names.Select((name, i) => new MethodInfo { Index = i, TypeIndex = 0, Name = name, Def = methods[i], Address = 0x20000 + (ulong)i * 0x100 }).ToArray(),
        };
        image.Il2Cpp = program;
        return program;
    }
}
