using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Analysis;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Metadata;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptClassBuilder
{
    private const ushort PublicFlag = 0x0006;
    private const ushort StaticFlag = 0x0010;

    public static Result<NewScriptClass> Describe(CompiledScript compiled, BoundClass cls, ScriptSymbols symbols, ScriptTypeIndexes types, IReadOnlyDictionary<string, int> newClasses, IReadOnlyList<ulong> codeAddresses, string imageName)
    {
        if (compiled.Methods.Any(method => method.Target is not NewMethodTarget)) return Result<NewScriptClass>.Fail("a new script cannot also change game methods");
        string full = ScriptSymbols.Qualify(cls.Namespace, cls.Name);
        int parent = cls.BaseType is null ? ObjectType(symbols) : cls.BaseType.Kind == CsTypeKind.Class && cls.BaseType.TypeDef >= 0 ? cls.BaseType.TypeDef : -1;
        if (parent < 0) return Result<NewScriptClass>.Fail("only a game class can be the base of a new script class");
        if (cls.Fields.Any(field => field.IsStatic)) return Result<NewScriptClass>.Fail("static fields in new script classes are not supported yet");

        var storage = new List<(uint Size, uint Align)>();
        foreach (var field in cls.Fields)
        {
            if (symbols.StorageOf(field.Type) is not { } slot) return Result<NewScriptClass>.Fail($"field {field.Name} has a type that is not supported in scripts yet");
            storage.Add(slot);
        }
        var placed = ScriptFieldLayout.Place(symbols.InstanceSize(parent), storage);
        var fields = new List<NewScriptField>();
        for (int i = 0; i < cls.Fields.Count; i++)
        {
            var typeIndex = types.Find(cls.Fields[i].Type, newClasses);
            if (!typeIndex.IsOk) return Result<NewScriptClass>.Fail($"field {cls.Fields[i].Name}: {typeIndex.Error}");
            fields.Add(new NewScriptField(cls.Fields[i].Name, typeIndex.Value!, placed.Offsets[i]));
        }

        var methods = new List<NewScriptMethod>();
        for (int i = 0; i < compiled.BoundMethods.Count; i++)
        {
            var bound = compiled.BoundMethods[i];
            if (bound.Target is not NewMethodTarget target || target.TypeName != full) continue;
            var returned = types.Find(bound.ReturnType, newClasses);
            if (!returned.IsOk) return Result<NewScriptClass>.Fail($"{bound.Name}: {returned.Error}");
            var parameters = new List<NewScriptParameter>();
            foreach (var parameter in bound.Parameters)
            {
                if (parameter.ByRef) return Result<NewScriptClass>.Fail($"{bound.Name}: ref and out parameters are not supported in new script classes yet");
                var parameterType = types.Find(parameter.Type, newClasses);
                if (!parameterType.IsOk) return Result<NewScriptClass>.Fail($"{bound.Name}: {parameterType.Error}");
                if (ArgumentOf(symbols, parameter.Type) is not { } argument) return Result<NewScriptClass>.Fail($"{bound.Name}: parameter {parameter.Name} has a type that is not supported in scripts yet");
                parameters.Add(new NewScriptParameter(parameter.Name, parameterType.Value!, argument));
            }
            ushort flags = (ushort)(PublicFlag | (bound.IsStatic ? StaticFlag : 0));
            methods.Add(new NewScriptMethod(bound.Name, returned.Value!, flags, parameters, codeAddresses[i]));
        }
        return Result<NewScriptClass>.Ok(new NewScriptClass(imageName, cls.Namespace, cls.Name, parent, (uint)placed.InstanceSize, fields, methods));
    }

    public static Result<ScriptRegistrationResult> Register(ElfTransaction transaction, BinaryImage image, Il2CppProgram program, byte[] metadata, IReadOnlyList<string> sources)
    {
        if (sources.Count == 0) return Result<ScriptRegistrationResult>.Fail("no new classes to register");
        var compiled = new List<CompiledScript>();
        var classes = new List<BoundClass>();
        foreach (var source in sources)
        {
            var region = transaction.AddData(ScriptBlock.DataRegion, 8);
            if (!region.IsOk) return Result<ScriptRegistrationResult>.Fail(region.Error!);
            var script = ScriptCompiler.Compile(program, image, source, new ScriptCompileOptions { DataBase = region.Value! });
            if (!script.IsOk) return Result<ScriptRegistrationResult>.Fail(script.Error!);
            if (script.Value!.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) is { } error) return Result<ScriptRegistrationResult>.Fail(error.Message);
            if (script.Value.Classes.Count != 1) return Result<ScriptRegistrationResult>.Fail("a new script must declare exactly one class");
            if (script.Value.Data.Length > 0) transaction.Write(region.Value!, script.Value.Data);
            compiled.Add(script.Value);
            classes.Add(script.Value.Classes[0]);
        }
        var symbols = new ScriptSymbols(program);
        var types = new ScriptTypeIndexes(program);
        var newClasses = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < classes.Count; i++) newClasses[ScriptSymbols.Qualify(classes[i].Namespace, classes[i].Name)] = (int)program.Reg.TypesCount + i;
        var described = new List<NewScriptClass>();
        for (int i = 0; i < compiled.Count; i++)
        {
            var codes = compiled[i].Methods.Select(method => new ScriptCode(method.Words, method.Fixups)).ToList();
            ulong size = ScriptPlacement.Size(codes);
            var start = transaction.ReserveCode(size);
            if (!start.IsOk) return Result<ScriptRegistrationResult>.Fail(start.Error!);
            var (addresses, end) = ScriptPlacement.Layout(codes, start.Value!);
            var bytes = new byte[size];
            var written = ScriptPlacement.Write(bytes, start.Value!, codes, addresses, end, start.Value!);
            if (!written.IsOk) return Result<ScriptRegistrationResult>.Fail(written.Error!);
            transaction.Write(start.Value!, bytes);
            var cls = Describe(compiled[i], classes[i], symbols, types, newClasses, addresses, ScriptNewClass.ImageName);
            if (!cls.IsOk) return Result<ScriptRegistrationResult>.Fail(cls.Error!);
            described.Add(cls.Value!);
        }
        return ScriptClassRegistration.Register(transaction, image, program, metadata, described);
    }

    private static int ObjectType(ScriptSymbols symbols) => symbols.TopLevelTypes("System.Object") is { Count: > 0 } objects ? objects[0] : -1;

    private static ScriptArgument? ArgumentOf(ScriptSymbols symbols, CsType type)
    {
        if (type.IsReference) return new ScriptArgument(ScriptArgumentKind.Reference);
        if (type.Kind is CsTypeKind.Float) return new ScriptArgument(ScriptArgumentKind.Float32);
        if (type.Kind is CsTypeKind.Double) return new ScriptArgument(ScriptArgumentKind.Float64);
        if (symbols.StorageOf(type) is not { } storage) return null;
        return storage.Size == 8 ? new ScriptArgument(ScriptArgumentKind.Integer64) : storage.Size <= 4 ? new ScriptArgument(ScriptArgumentKind.Integer32) : null;
    }
}
