using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.Builder;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp.IlRecovery;

namespace CppSpy.Core.Il2Cpp;

public static class DllExporter
{
    public static void Write(Il2CppProgram program, string outputFolder, CSharpOptions? options = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputFolder);
        var builder = new DummyDllBuilder(program, options?.CallAnalysis);
        WriteModules(builder.Build(cancellationToken), outputFolder, progress, cancellationToken);
    }

    public static IlRecoveryReport WriteNormal(Il2CppProgram program, string outputFolder, CSharpOptions? options = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputFolder);
        var builder = new DummyDllBuilder(program, options?.CallAnalysis);
        var modules = builder.Build(cancellationToken);
        var report = IlGenerator.FillBodies(program, builder, progress, cancellationToken);
        WriteModules(modules, outputFolder, progress, cancellationToken);
        report.Write(Path.Combine(outputFolder, "il_recovery.txt"));
        return report;
    }

    private static void WriteModules(List<ModuleDefinition> modules, string outputFolder, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var fileBuilder = new ManagedPEFileBuilder();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        foreach (var module in modules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = module.ToPEImage(new ManagedPEImageBuilder());
            fileBuilder.CreateFile(image).Write(Path.Combine(outputFolder, ModuleFileName.Pick(module.Name!, usedNames)));
            progress?.Report($"writing DLLs... {++done} / {modules.Count}");
        }
    }
}

internal sealed class DummyDllBuilder
{
    private const string CallAnalysisNamespace = "Cpp2ILInjected.CallAnalysis";

    private readonly Il2CppProgram _p;
    private readonly Constants _constants;
    private readonly IReadOnlyDictionary<int, MethodCalls>? _callAnalysis;
    private readonly int _attributeType;
    private readonly int _systemType;
    private readonly Dictionary<(string Module, string Name), MethodDefinition> _injectedAttributes = new();
    private readonly Dictionary<int, TypeDefinition> _types = new();
    private readonly Dictionary<int, MethodDefinition> _methods = new();
    private readonly Dictionary<int, FieldDefinition> _fields = new();
    private readonly Dictionary<(string Module, int TypeDef), ITypeDefOrRef> _references = new();
    private readonly Dictionary<(string Module, int Method), IMethodDefOrRef> _methodReferences = new();
    private readonly Dictionary<(string Module, int Field), IFieldDescriptor> _fieldReferences = new();
    private AssemblyReference?[] _assemblyReferences = Array.Empty<AssemblyReference?>();
    private ModuleDefinition?[] _modules = Array.Empty<ModuleDefinition?>();

    public DummyDllBuilder(Il2CppProgram program, IReadOnlyDictionary<int, MethodCalls>? callAnalysis)
    {
        _p = program;
        _constants = new Constants(program);
        _callAnalysis = callAnalysis;
        _attributeType = Array.FindIndex(program.Types, type => type.ImageIndex >= 0 && type.DeclaringIndex < 0 && type.Namespace == "System" && type.RawName == "Attribute");
        _systemType = Array.FindIndex(program.Types, type => type.ImageIndex >= 0 && type.DeclaringIndex < 0 && type.Namespace == "System" && type.RawName == "Type");
    }

    public IReadOnlyDictionary<int, MethodDefinition> Methods => _methods;

    public List<ModuleDefinition> Build(CancellationToken cancellationToken)
    {
        var modules = new ModuleDefinition?[_p.Images.Length];
        _modules = modules;
        var assemblies = new AssemblyDefinition?[_p.Images.Length];
        int corlibIndex = Array.FindIndex(_p.Images, image => image.Name.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase));

        AssemblyDefinition? corlib = corlibIndex >= 0 ? CreateAssembly(corlibIndex) : null;
        _assemblyReferences = new AssemblyReference?[_p.Images.Length];
        for (int i = 0; i < _p.Images.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            assemblies[i] = i == corlibIndex ? corlib : CreateAssembly(i);
            if (assemblies[i] is { } assembly) _assemblyReferences[i] = new AssemblyReference(assembly);
        }

        var corlibReference = corlib is null ? null : new AssemblyReference(corlib);
        for (int i = 0; i < _p.Images.Length; i++)
        {
            if (assemblies[i] is not { } assembly) continue;
            var module = new ModuleDefinition(_p.Images[i].Name, i == corlibIndex ? null : corlibReference);
            assembly.Modules.Add(module);
            modules[i] = module;
        }

        for (int i = 0; i < _p.Images.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (modules[i] is not { } module) continue;
            foreach (int typeIndex in TopLevelTypes(i))
                module.TopLevelTypes.Add(CreateType(module, typeIndex));
        }

        foreach (var (typeIndex, definition) in _types.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            Populate(_modules[_p.Types[typeIndex].ImageIndex]!, typeIndex, definition);
        }

        return modules.OfType<ModuleDefinition>().ToList();
    }

    private IEnumerable<int> TopLevelTypes(int imageIndex)
    {
        var image = _p.Images[imageIndex];
        for (int typeIndex = image.FirstType; typeIndex < image.FirstType + image.TypeCount && typeIndex < _p.Types.Length; typeIndex++)
            if (_p.Types[typeIndex].DeclaringIndex < 0 && _p.Types[typeIndex].RawName != "<Module>") yield return typeIndex;
    }

    private AssemblyDefinition CreateAssembly(int imageIndex)
    {
        var image = _p.Images[imageIndex];
        return new AssemblyDefinition(image.ShortName, VersionOf(imageIndex));
    }

    private Version VersionOf(int imageIndex)
    {
        if (imageIndex >= _p.Meta.Images.Length) return new Version(0, 0, 0, 0);
        int assemblyIndex = _p.Meta.Images[imageIndex].AssemblyIndex;
        if (assemblyIndex < 0 || assemblyIndex >= _p.Meta.Assemblies.Length) return new Version(0, 0, 0, 0);
        var assembly = _p.Meta.Assemblies[assemblyIndex];
        return new Version(assembly.Major, assembly.Minor, assembly.Build, assembly.Revision);
    }

    private TypeDefinition CreateType(ModuleDefinition module, int typeIndex)
    {
        var info = _p.Types[typeIndex];
        string ns = info.DeclaringIndex < 0 ? info.Namespace : string.Empty;
        var definition = new TypeDefinition(ns, TypeName(typeIndex), (TypeAttributes)info.Def.Flags);
        AddGenericParameters(definition.GenericParameters, info.Def.GenericContainerIndex);
        _types[typeIndex] = definition;

        foreach (int nested in info.Nested)
            definition.NestedTypes.Add(CreateType(module, nested));

        return definition;
    }

    private void Populate(ModuleDefinition module, int typeIndex, TypeDefinition definition)
    {
        var info = _p.Types[typeIndex];
        var meta = _p.Meta.Types[typeIndex];

        if (meta.ParentIndex >= 0)
            definition.BaseType = ReferenceFor(module, _p.TypeTable.Get(meta.ParentIndex));

        for (int i = 0; i < meta.InterfacesCount; i++)
        {
            int interfaceIndex = meta.InterfacesStart + i;
            if (interfaceIndex < 0 || interfaceIndex >= _p.Meta.Interfaces.Length) continue;
            definition.Interfaces.Add(new InterfaceImplementation(ReferenceFor(module, _p.TypeTable.Get(_p.Meta.Interfaces[interfaceIndex]))));
        }

        foreach (int fieldIndex in _p.TypeFields(typeIndex))
        {
            var field = _p.Meta.Fields[fieldIndex];
            var signature = new FieldSignature(ToSignature(module, _p.TypeTable.Get(field.TypeIndex)));
            var fieldDefinition = new FieldDefinition(_p.FieldDisplayName(fieldIndex), (FieldAttributes)_p.FieldAttributes(fieldIndex), signature);
            definition.Fields.Add(fieldDefinition);
            _fields[fieldIndex] = fieldDefinition;
            AddFieldConstant(fieldIndex, fieldDefinition);
        }

        foreach (int methodIndex in _p.TypeMethods(typeIndex))
        {
            var method = CreateMethod(module, methodIndex, info.IsInterface);
            definition.Methods.Add(method);
            AddCallAnalysisAttributes(module, methodIndex, method);
        }

        for (int i = 0; i < meta.PropertyCount; i++)
            AddProperty(module, definition, meta.PropertyStart + i, meta.MethodStart);

        for (int i = 0; i < meta.EventCount; i++)
            AddEvent(module, definition, meta.EventStart + i, meta.MethodStart);
    }

    private MethodDefinition CreateMethod(ModuleDefinition module, int methodIndex, bool declaringIsInterface)
    {
        var method = _p.Methods[methodIndex];
        var def = method.Def;
        var signature = SignatureFor(module, methodIndex);

        var definition = new MethodDefinition(_p.Names.Method(methodIndex), (MethodAttributes)def.Flags, signature);
        AddGenericParameters(definition.GenericParameters, def.GenericContainerIndex);
        if (definition.GenericParameters.Count > 0)
        {
            signature.GenericParameterCount = definition.GenericParameters.Count;
            signature.Attributes |= CallingConventionAttributes.Generic;
        }

        for (int i = 0; i < def.ParameterCount; i++)
        {
            var parameter = _p.Meta.Parameters[def.ParameterStart + i];
            var constant = ParameterConstant(def.ParameterStart + i);
            var parameterDefinition = new ParameterDefinition((ushort)(i + 1), _p.Meta.GetString(parameter.NameIndex), constant is null ? 0 : (ParameterAttributes)0x1000);
            parameterDefinition.Constant = constant;
            definition.ParameterDefinitions.Add(parameterDefinition);
        }

        _methods[methodIndex] = definition;

        bool hasBody = !method.IsAbstract && !(declaringIsInterface && !method.IsStatic);
        if (hasBody)
        {
            var body = new CilMethodBody();
            body.Instructions.Add(new CilInstruction(CilOpCodes.Ldnull));
            body.Instructions.Add(new CilInstruction(CilOpCodes.Throw));
            definition.CilMethodBody = body;
        }

        return definition;
    }

    private void AddFieldConstant(int fieldIndex, FieldDefinition definition)
    {
        if (!_constants.TryFieldDefault(fieldIndex, out var defaultValue)) return;
        var type = _p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex);
        definition.Constant = DllConstants.FromValue(_constants.Read(type, defaultValue.DataIndex));
    }

    private Constant? ParameterConstant(int parameterIndex)
    {
        if (!_constants.TryParamDefault(parameterIndex, out var defaultValue) || (_p.ParamAttrs(parameterIndex) & 0x1000) == 0) return null;
        var type = _p.TypeTable.Get(_p.Meta.Parameters[parameterIndex].TypeIndex);
        return DllConstants.FromValue(_constants.Read(type, defaultValue.DataIndex));
    }

    private void AddCallAnalysisAttributes(ModuleDefinition module, int methodIndex, MethodDefinition definition)
    {
        if (_attributeType < 0 || _systemType < 0 || _callAnalysis?.GetValueOrDefault(methodIndex) is not { } calls) return;
        if (calls.DeduplicatedMethod) definition.CustomAttributes.Add(new CustomAttribute(InjectedAttribute(module, "DeduplicatedMethodAttribute")));
        AddCountAttribute(module, definition, "CallerCountAttribute", calls.CallerCount);
        foreach (int calledMethod in calls.Calls) AddCallsAttribute(module, definition, calledMethod);
        if (calls.CallsDeduplicatedMethods > 0) AddCountAttribute(module, definition, "CallsDeduplicatedMethodsAttribute", calls.CallsDeduplicatedMethods);
        if (calls.CallsUnknownMethods > 0) AddCountAttribute(module, definition, "CallsUnknownMethodsAttribute", calls.CallsUnknownMethods);
    }

    private void AddCountAttribute(ModuleDefinition module, MethodDefinition definition, string name, int count)
    {
        var int32 = module.CorLibTypeFactory.Int32;
        var signature = new CustomAttributeSignature();
        signature.NamedArguments.Add(new CustomAttributeNamedArgument(CustomAttributeArgumentMemberType.Field, "Count", int32, new CustomAttributeArgument(int32, count)));
        definition.CustomAttributes.Add(new CustomAttribute(InjectedAttribute(module, name, ("Count", int32)), signature));
    }

    private void AddCallsAttribute(ModuleDefinition module, MethodDefinition definition, int calledMethod)
    {
        var factory = module.CorLibTypeFactory;
        var objectArray = new SzArrayTypeSignature(factory.Object);
        var constructor = InjectedAttribute(module, "CallsAttribute", ("Type", factory.Object), ("Member", factory.String), ("MemberTypeParameters", objectArray), ("MemberParameters", objectArray), ("ReturnType", factory.Object));
        var target = _p.Methods[calledMethod];
        var declaringType = new TypeRef { Code = _p.Types[target.TypeIndex].IsValueType ? Et.ValueType : Et.Class, TypeDef = target.TypeIndex };

        var signature = new CustomAttributeSignature();
        signature.NamedArguments.Add(Field("Type", factory.Object, new CustomAttributeArgument(factory.Object, TypeValue(module, declaringType))));
        signature.NamedArguments.Add(Field("Member", factory.String, new CustomAttributeArgument(factory.String, _p.Names.Method(calledMethod))));
        var genericParameters = _p.MethodGenericParams(target);
        if (genericParameters.Count > 0)
            signature.NamedArguments.Add(Field("MemberTypeParameters", objectArray, new CustomAttributeArgument(objectArray, genericParameters.Select(name => (object)new BoxedArgument(factory.String, name)))));
        if (target.Def.ParameterCount > 0)
        {
            var parameters = new List<object>();
            for (int i = 0; i < target.Def.ParameterCount; i++)
            {
                int parameterIndex = target.Def.ParameterStart + i;
                if (parameterIndex < 0 || parameterIndex >= _p.Meta.Parameters.Length) break;
                parameters.Add(TypeValue(module, _p.TypeTable.Get(_p.Meta.Parameters[parameterIndex].TypeIndex)));
            }
            signature.NamedArguments.Add(Field("MemberParameters", objectArray, new CustomAttributeArgument(objectArray, parameters)));
        }
        signature.NamedArguments.Add(Field("ReturnType", factory.Object, new CustomAttributeArgument(factory.Object, TypeValue(module, _p.TypeTable.Get(target.Def.ReturnType)))));
        definition.CustomAttributes.Add(new CustomAttribute(constructor, signature));
    }

    private static CustomAttributeNamedArgument Field(string name, TypeSignature type, CustomAttributeArgument argument) =>
        new(CustomAttributeArgumentMemberType.Field, name, type, argument);

    private BoxedArgument TypeValue(ModuleDefinition module, TypeRef type) => type.HasAnyGenericParameters
        ? new BoxedArgument(module.CorLibTypeFactory.String, _p.TypeTable.Name(type, full: true))
        : new BoxedArgument(new TypeDefOrRefSignature(ReferenceFor(module, _systemType), false), ToSignature(module, type));

    private MethodDefinition InjectedAttribute(ModuleDefinition module, string name, params (string Name, TypeSignature Type)[] fields)
    {
        if (_injectedAttributes.TryGetValue((module.Name!, name), out var cached)) return cached;

        var attribute = new TypeDefinition(CallAnalysisNamespace, name, TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, ReferenceFor(module, _attributeType));
        foreach (var (fieldName, fieldType) in fields)
            attribute.Fields.Add(new FieldDefinition(fieldName, FieldAttributes.Public, new FieldSignature(fieldType)));

        var constructor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
        var body = new CilMethodBody();
        body.Instructions.Add(new CilInstruction(CilOpCodes.Ldnull));
        body.Instructions.Add(new CilInstruction(CilOpCodes.Throw));
        constructor.CilMethodBody = body;
        attribute.Methods.Add(constructor);

        module.TopLevelTypes.Add(attribute);
        _injectedAttributes[(module.Name!, name)] = constructor;
        return constructor;
    }

    private MethodSignature SignatureFor(ModuleDefinition module, int methodIndex)
    {
        var method = _p.Methods[methodIndex];
        var def = method.Def;
        var returnType = ToSignature(module, _p.TypeTable.Get(def.ReturnType));
        var parameterTypes = new List<TypeSignature>();
        for (int i = 0; i < def.ParameterCount; i++)
            parameterTypes.Add(ToSignature(module, _p.TypeTable.Get(_p.Meta.Parameters[def.ParameterStart + i].TypeIndex)));

        return method.IsStatic
            ? MethodSignature.CreateStatic(returnType, parameterTypes)
            : MethodSignature.CreateInstance(returnType, parameterTypes);
    }

    public IMethodDefOrRef? MethodFor(ModuleDefinition module, int methodIndex)
    {
        if (!_methods.TryGetValue(methodIndex, out var definition)) return null;
        if (definition.DeclaringModule == module) return definition;
        if (_methodReferences.TryGetValue((module.Name!, methodIndex), out var cached)) return cached;
        var reference = new MemberReference(ReferenceFor(module, _p.Methods[methodIndex].TypeIndex), definition.Name, SignatureFor(module, methodIndex));
        _methodReferences[(module.Name!, methodIndex)] = reference;
        return reference;
    }

    public IFieldDescriptor? FieldFor(ModuleDefinition module, int fieldIndex)
    {
        if (!_fields.TryGetValue(fieldIndex, out var definition)) return null;
        if (definition.DeclaringModule == module) return definition;
        if (_fieldReferences.TryGetValue((module.Name!, fieldIndex), out var cached)) return cached;
        var signature = new FieldSignature(ToSignature(module, _p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex)));
        var reference = new MemberReference(ReferenceFor(module, _p.Index.FieldOwner(fieldIndex)), definition.Name, signature);
        _fieldReferences[(module.Name!, fieldIndex)] = reference;
        return reference;
    }

    private void AddProperty(ModuleDefinition module, TypeDefinition owner, int propertyIndex, int methodStart)
    {
        if (propertyIndex < 0 || propertyIndex >= _p.Meta.Properties.Length) return;
        var property = _p.Meta.Properties[propertyIndex];
        var getter = MethodAt(methodStart, property.Get);
        var setter = MethodAt(methodStart, property.Set);
        var source = getter ?? setter;
        if (source is null) return;

        TypeSignature type = getter is not null
            ? getter.Signature!.ReturnType
            : setter!.Signature!.ParameterTypes[^1];
        var parameters = getter?.Signature!.ParameterTypes.ToList() ?? setter!.Signature!.ParameterTypes.Take(setter.Signature.ParameterTypes.Count - 1).ToList();

        var signature = source.IsStatic
            ? PropertySignature.CreateStatic(type, parameters)
            : PropertySignature.CreateInstance(type, parameters);

        var definition = new PropertyDefinition(_p.Names.Property(propertyIndex), (PropertyAttributes)(ushort)property.Attrs, signature);
        definition.SetSemanticMethods(getter, setter);
        owner.Properties.Add(definition);
    }

    private void AddEvent(ModuleDefinition module, TypeDefinition owner, int eventIndex, int methodStart)
    {
        if (eventIndex < 0 || eventIndex >= _p.Meta.Events.Length) return;
        var eventDef = _p.Meta.Events[eventIndex];
        var eventType = _p.TypeTable.Get(eventDef.TypeIndex);
        if (eventType.TypeDef < 0) return;

        var add = MethodAt(methodStart, eventDef.Add);
        var remove = MethodAt(methodStart, eventDef.Remove);
        var raise = MethodAt(methodStart, eventDef.Raise);
        var definition = new EventDefinition(_p.Names.Event(eventIndex), EventAttributes.None, ReferenceFor(module, eventType));
        definition.SetSemanticMethods(add, remove, raise);
        owner.Events.Add(definition);
    }

    private MethodDefinition? MethodAt(int methodStart, int relative)
    {
        if (relative < 0) return null;
        return _methods.GetValueOrDefault(methodStart + relative);
    }

    public TypeSignature ToSignature(ModuleDefinition module, TypeRef type)
    {
        var factory = module.CorLibTypeFactory;
        TypeSignature signature = type.Code switch
        {
            Et.Void => factory.Void,
            Et.Boolean => factory.Boolean,
            Et.Char => factory.Char,
            Et.I1 => factory.SByte,
            Et.U1 => factory.Byte,
            Et.I2 => factory.Int16,
            Et.U2 => factory.UInt16,
            Et.I4 => factory.Int32,
            Et.U4 => factory.UInt32,
            Et.I8 => factory.Int64,
            Et.U8 => factory.UInt64,
            Et.R4 => factory.Single,
            Et.R8 => factory.Double,
            Et.String => factory.String,
            Et.I => factory.IntPtr,
            Et.U => factory.UIntPtr,
            Et.Class or Et.ValueType when type.TypeDef >= 0 => new TypeDefOrRefSignature(ReferenceFor(module, type), type.Code == Et.ValueType),
            Et.GenericInst when type.TypeDef >= 0 => new GenericInstanceTypeSignature(ReferenceFor(module, type), type.IsValueType, type.Args.Select(arg => ToSignature(module, arg)).ToArray()),
            Et.SzArray when type.Element is not null => new SzArrayTypeSignature(ToSignature(module, type.Element)),
            Et.Array when type.Element is not null => new ArrayTypeSignature(ToSignature(module, type.Element), type.Rank),
            Et.Ptr when type.Element is not null => new PointerTypeSignature(ToSignature(module, type.Element)),
            Et.Var or Et.MVar => (TypeSignature?)GenericParameter(type.GenericParam) ?? factory.Object,
            _ => factory.Object,
        };
        return type.ByRef ? new ByReferenceTypeSignature(signature) : signature;
    }

    private GenericParameterSignature? GenericParameter(int index)
    {
        if (index < 0 || index >= _p.Meta.GenericParams.Length) return null;
        var parameter = _p.Meta.GenericParams[index];
        if (parameter.OwnerIndex < 0 || parameter.OwnerIndex >= _p.Meta.GenericContainers.Length) return null;
        var container = _p.Meta.GenericContainers[parameter.OwnerIndex];
        var kind = container.IsMethod != 0 ? GenericParameterType.Method : GenericParameterType.Type;
        return new GenericParameterSignature(kind, index - container.GenericParameterStart);
    }

    private void AddGenericParameters(IList<GenericParameter> list, int containerIndex)
    {
        if (containerIndex < 0 || containerIndex >= _p.Meta.GenericContainers.Length) return;
        var container = _p.Meta.GenericContainers[containerIndex];
        for (int i = 0; i < container.TypeArgc; i++)
        {
            int parameterIndex = container.GenericParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= _p.Meta.GenericParams.Length) continue;
            list.Add(new GenericParameter(_p.Meta.GetString(_p.Meta.GenericParams[parameterIndex].NameIndex)));
        }
    }

    private ITypeDefOrRef ReferenceFor(ModuleDefinition module, TypeRef type) => ReferenceFor(module, type.TypeDef);

    public ITypeDefOrRef ReferenceFor(ModuleDefinition module, int typeIndex)
    {
        if (_types.TryGetValue(typeIndex, out var local) && _modules[_p.Types[typeIndex].ImageIndex] == module) return local;
        if (_references.TryGetValue((module.Name!, typeIndex), out var cached)) return cached;

        var info = _p.Types[typeIndex];
        IResolutionScope scope = info.DeclaringIndex >= 0
            ? (IResolutionScope)ReferenceFor(module, info.DeclaringIndex)
            : _assemblyReferences[info.ImageIndex] ?? throw new InvalidOperationException($"no assembly for image {info.ImageIndex}");
        string ns = info.DeclaringIndex < 0 ? info.Namespace : string.Empty;
        var reference = new TypeReference(module, scope, ns, TypeName(typeIndex));
        _references[(module.Name!, typeIndex)] = reference;
        return reference;
    }

    private string TypeName(int typeIndex)
    {
        var info = _p.Types[typeIndex];
        string name = _p.Names.OverrideType(typeIndex) ?? info.Name;
        return info.Arity > 0 && !name.Contains('`') ? $"{name}`{info.Arity}" : name;
    }
}
