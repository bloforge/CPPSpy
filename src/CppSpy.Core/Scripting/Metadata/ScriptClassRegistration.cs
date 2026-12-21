using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public static class ScriptClassRegistration
{
    private const uint PublicClassFlags = 0x00000001;
    private const ushort StaticMethodFlag = 0x0010;

    public static Result<ScriptRegistrationResult> Register(ElfTransaction transaction, BinaryImage image, Il2CppProgram program, byte[] metadata, IReadOnlyList<NewScriptClass> classes)
    {
        if (classes.Count == 0) return Result<ScriptRegistrationResult>.Fail("no classes to register");
        var writer = MetadataWriter.Open(metadata);
        if (!writer.IsOk) return Result<ScriptRegistrationResult>.Fail(writer.Error!);

        var registrations = new List<ScriptTypeRegistration>();
        var modules = new List<ScriptModule>();
        var typeIndexes = new List<int>();
        int byvalTypeIndex = (int)program.Reg.TypesCount;
        int staticTypeIndex = byvalTypeIndex + classes.Count;
        var staticSources = new List<int>();
        var imageIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        var moduleMethods = new Dictionary<string, List<ScriptModuleMethod>>(StringComparer.Ordinal);
        foreach (var script in classes)
        {
            var check = Validate(program, script);
            if (!check.IsOk) return Result<ScriptRegistrationResult>.Fail(check.Error!);
            if (!imageIndexes.TryGetValue(script.ImageName, out int imageIndex))
            {
                var added = writer.Value!.AddImage(script.ImageName);
                if (!added.IsOk) return Result<ScriptRegistrationResult>.Fail(added.Error!);
                imageIndexes[script.ImageName] = imageIndex = added.Value;
            }
            var fields = new List<ScriptFieldSpec>();
            foreach (var field in script.Fields)
            {
                if (!field.IsStatic) fields.Add(new ScriptFieldSpec(field.Name, field.TypeIndex));
                else
                {
                    fields.Add(new ScriptFieldSpec(field.Name, staticTypeIndex++));
                    staticSources.Add(field.TypeIndex);
                }
            }
            int typeDefIndex = writer.Value!.TypeCount;
            var addedType = writer.Value.AddType(imageIndex, Spec(script, byvalTypeIndex++, fields));
            if (!addedType.IsOk) return Result<ScriptRegistrationResult>.Fail(addedType.Error!);

            typeIndexes.Add(typeDefIndex);
            registrations.Add(new ScriptTypeRegistration(typeDefIndex, IsValueType: false, Attributes: 0, FieldOffsets: script.Fields.Select(field => field.Offset).ToList(), InstanceSize: script.InstanceSize, StaticFieldsSize: script.StaticFieldsSize));
            if (!moduleMethods.TryGetValue(script.ImageName, out var methods)) moduleMethods[script.ImageName] = methods = new List<ScriptModuleMethod>();
            methods.AddRange(script.Methods.Select(ModuleMethod));
        }
        foreach (var (name, methods) in moduleMethods) modules.Add(new ScriptModule(name, methods));

        var types = RegistrationGrowth.AddTypes(transaction, image, program.Reg, program.Meta.GenericMethodTable is not null, registrations, staticSources);
        if (!types.IsOk) return Result<ScriptRegistrationResult>.Fail(types.Error!);
        var code = CodeRegistrationGrowth.AddModules(transaction, image, program.Reg, modules);
        if (!code.IsOk) return Result<ScriptRegistrationResult>.Fail(code.Error!);
        return Result<ScriptRegistrationResult>.Ok(new ScriptRegistrationResult(writer.Value!.Build(), typeIndexes));
    }

    private static Result<bool> Validate(Il2CppProgram program, NewScriptClass script)
    {
        if (string.IsNullOrEmpty(script.Name)) return Result<bool>.Fail("class name is empty");
        if (script.ParentTypeIndex < 0 || script.ParentTypeIndex >= program.Meta.Types.Length)
            return Result<bool>.Fail("parent type is outside the type table");
        if (script.Fields.Any(field => field.Offset < 0)) return Result<bool>.Fail("field offset is negative");
        if (script.Fields.Any(field => field.IsStatic && (ulong)field.Offset >= script.StaticFieldsSize))
            return Result<bool>.Fail($"static field of {script.Name} is outside its static block");
        if (script.Fields.Any(field => field.IsStatic && (field.TypeIndex < 0 || field.TypeIndex >= program.Reg.TypesCount)))
            return Result<bool>.Fail($"static field of {script.Name} has a type that is not in the build");
        if (script.Methods.Count == 0) return Result<bool>.Fail($"{script.Name} has no methods");
        return Result<bool>.Ok(true);
    }

    private static ScriptTypeSpec Spec(NewScriptClass script, int byvalTypeIndex, IReadOnlyList<ScriptFieldSpec> fields) => new(
        script.Name,
        script.Namespace,
        byvalTypeIndex,
        script.ParentTypeIndex,
        PublicClassFlags,
        fields,
        script.Methods.Select(method => new ScriptMethodSpec(
            method.Name,
            method.ReturnTypeIndex,
            method.Flags,
            method.Parameters.Select(parameter => new ScriptParameterSpec(parameter.Name, parameter.TypeIndex)).ToList())).ToList());

    private static ScriptModuleMethod ModuleMethod(NewScriptMethod method) => new(
        method.Code,
        (method.Flags & StaticMethodFlag) == 0,
        method.Parameters.Select(parameter => parameter.Argument).ToList());
}
