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
            int typeDefIndex = writer.Value!.TypeCount;
            var addedType = writer.Value.AddType(imageIndex, Spec(script, byvalTypeIndex++));
            if (!addedType.IsOk) return Result<ScriptRegistrationResult>.Fail(addedType.Error!);

            typeIndexes.Add(typeDefIndex);
            registrations.Add(new ScriptTypeRegistration(typeDefIndex, IsValueType: false, Attributes: 0, FieldOffsets: script.Fields.Select(field => field.Offset).ToList(), InstanceSize: script.InstanceSize));
            if (!moduleMethods.TryGetValue(script.ImageName, out var methods)) moduleMethods[script.ImageName] = methods = new List<ScriptModuleMethod>();
            methods.AddRange(script.Methods.Select(ModuleMethod));
        }
        foreach (var (name, methods) in moduleMethods) modules.Add(new ScriptModule(name, methods));

        var types = RegistrationGrowth.AddTypes(transaction, image, program.Reg, program.Meta.GenericMethodTable is not null, registrations);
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
        if (script.Methods.Count == 0) return Result<bool>.Fail($"{script.Name} has no methods");
        return Result<bool>.Ok(true);
    }

    private static ScriptTypeSpec Spec(NewScriptClass script, int byvalTypeIndex) => new(
        script.Name,
        script.Namespace,
        byvalTypeIndex,
        script.ParentTypeIndex,
        PublicClassFlags,
        script.Fields.Select(field => new ScriptFieldSpec(field.Name, field.TypeIndex)).ToList(),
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
