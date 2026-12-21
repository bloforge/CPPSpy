using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public static class ScriptClassRegistration
{
    private const uint PublicClassFlags = 0x00000001;

    public static Result<ScriptClassRegistrationResult> Register(BinaryImage image, Il2CppProgram program, byte[] metadata, NewScriptClass script)
    {
        if (string.IsNullOrEmpty(script.Name)) return Result<ScriptClassRegistrationResult>.Fail("class name is empty");
        if (script.ParentTypeIndex < 0 || script.ParentTypeIndex >= program.Meta.Types.Length)
            return Result<ScriptClassRegistrationResult>.Fail("parent type is outside the type table");
        if (script.Fields.Any(field => field.Offset < 0)) return Result<ScriptClassRegistrationResult>.Fail("field offset is negative");

        var writer = MetadataWriter.Open(metadata);
        if (!writer.IsOk) return Result<ScriptClassRegistrationResult>.Fail(writer.Error!);
        var imageIndex = writer.Value!.AddImage(script.ImageName);
        if (!imageIndex.IsOk) return Result<ScriptClassRegistrationResult>.Fail(imageIndex.Error!);
        int typeDefIndex = writer.Value.TypeCount;
        var spec = new ScriptTypeSpec(
            script.Name,
            script.Namespace,
            (int)program.Reg.TypesCount,
            script.ParentTypeIndex,
            PublicClassFlags,
            script.Fields.Select(field => new ScriptFieldSpec(field.Name, field.TypeIndex)).ToList(),
            []);
        var added = writer.Value.AddType(imageIndex.Value, spec);
        if (!added.IsOk) return Result<ScriptClassRegistrationResult>.Fail(added.Error!);

        var registration = new ScriptTypeRegistration(
            typeDefIndex,
            IsValueType: false,
            Attributes: 0,
            FieldOffsets: script.Fields.Select(field => field.Offset).ToList(),
            InstanceSize: script.InstanceSize);
        var transaction = new ElfTransaction(image.Raw);
        var growth = RegistrationGrowth.AddTypes(transaction, image, program.Reg, program.Meta.GenericMethodTable is not null, [registration]);
        if (!growth.IsOk) return Result<ScriptClassRegistrationResult>.Fail(growth.Error!);
        var library = transaction.Commit();
        if (!library.IsOk) return Result<ScriptClassRegistrationResult>.Fail(library.Error!);

        return Result<ScriptClassRegistrationResult>.Ok(new ScriptClassRegistrationResult(library.Value!, writer.Value.Build(), typeDefIndex, script.ImageName));
    }
}
