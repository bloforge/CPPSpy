namespace CppSpy.Core.Assets;

public static class AnimatorControllerReader
{
    public sealed record Parameter(string Name, string Type);

    public sealed record Layer(string Name, float DefaultWeight, int StateMachine);

    public sealed record State(string Name, float Speed, bool Loop, int BlendTrees, IReadOnlyList<string> Transitions);

    public sealed record StateMachine(string DefaultState, IReadOnlyList<State> States, IReadOnlyList<string> AnyStateTransitions);

    public sealed record Info(string Name, IReadOnlyList<Parameter> Parameters, IReadOnlyList<Layer> Layers, IReadOnlyList<StateMachine> StateMachines, int ClipCount);

    private sealed record RawState(uint Name, float Speed, bool Loop, int BlendTrees, IReadOnlyList<uint> Transitions);

    private sealed record RawMachine(uint DefaultState, IReadOnlyList<RawState> States, IReadOnlyList<uint> AnyStateTransitions);

    private sealed record RawLayer(uint Binding, float DefaultWeight, int StateMachine);

    private const int PointerSize = 12;
    private const int ConditionSize = 16;

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<Info>.Fail(bytes.Error!);
        if (TextureReader.ParseVersion(file.UnityVersion) is not { } version)
            return Result<Info>.Fail($"unity version {file.UnityVersion} is not recognised");
        return ParseFields(bytes.Value!, version, file.BigEndian);
    }

    internal static Result<Info> ParseFields(byte[] data, (int Major, int Minor) version, bool bigEndian)
    {
        try
        {
            return Result<Info>.Ok(ReadFields(new ByteCursor(data, 0, data.Length, bigEndian), version));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    private static Info ReadFields(ByteCursor c, (int Major, int Minor) v)
    {
        string name = c.ReadLengthPrefixedString();
        c.ReadUInt32();
        var layers = new List<RawLayer>();
        int layerCount = CheckedCount(c, 4);
        for (int i = 0; i < layerCount; i++) layers.Add(ReadLayer(c, v));
        var machines = new List<RawMachine>();
        int machineCount = CheckedCount(c, 4);
        for (int i = 0; i < machineCount; i++) machines.Add(ReadStateMachine(c, v));
        var values = ReadValueConstants(c, v);
        SkipValueArray(c, v);
        var names = new Dictionary<uint, string>();
        int tosCount = CheckedCount(c, 8);
        for (int i = 0; i < tosCount; i++)
        {
            uint hash = c.ReadUInt32();
            names.TryAdd(hash, c.ReadLengthPrefixedString());
        }
        int clips = CheckedCount(c, PointerSize);
        c.Skip((long)PointerSize * clips);
        c.Skip(16);

        string Lookup(uint hash) => names.TryGetValue(hash, out var text) ? text : string.Empty;
        var parameters = values.Select(value => new Parameter(Lookup(value.Id), ParameterType(value.Type))).ToList();
        var layerInfo = layers.Select(layer => new Layer(Lookup(layer.Binding), layer.DefaultWeight, layer.StateMachine)).ToList();
        var machineInfo = machines.Select(machine => new StateMachine(
            Lookup(machine.DefaultState),
            machine.States.Select(state => new State(Lookup(state.Name), state.Speed, state.Loop, state.BlendTrees, state.Transitions.Select(Lookup).ToList())).ToList(),
            machine.AnyStateTransitions.Select(Lookup).ToList())).ToList();
        return new Info(name, parameters, layerInfo, machineInfo, clips);
    }

    private static RawLayer ReadLayer(ByteCursor c, (int Major, int Minor) v)
    {
        c.ReadUInt32();
        c.ReadUInt32();
        c.ReadUInt32();
        c.ReadUInt32();
        if (AtLeast(v, 5, 2)) c.ReadUInt32();
        int skeleton = CheckedCount(c, 8);
        c.Skip(8L * skeleton);
        uint binding = c.ReadUInt32();
        int stateMachine = c.ReadInt32();
        float weight = AtLeast(v, 4, 2) ? ReadFloat(c) : 0f;
        c.ReadBool();
        if (AtLeast(v, 4, 2)) c.ReadBool();
        c.Align4();
        return new RawLayer(binding, weight, stateMachine);
    }

    private static RawMachine ReadStateMachine(ByteCursor c, (int Major, int Minor) v)
    {
        int stateCount = CheckedCount(c, 4);
        var states = new List<RawState>(stateCount);
        for (int i = 0; i < stateCount; i++) states.Add(ReadState(c, v));
        int anyCount = CheckedCount(c, 4);
        var anyTransitions = new List<uint>(anyCount);
        for (int i = 0; i < anyCount; i++) anyTransitions.Add(ReadTransition(c, v));
        if (AtLeast(v, 5, 0))
        {
            int selectors = CheckedCount(c, 4);
            for (int i = 0; i < selectors; i++) SkipSelector(c);
        }
        uint defaultState = c.ReadUInt32();
        c.ReadUInt32();
        return new RawMachine(defaultState, states, anyTransitions);
    }

    private static RawState ReadState(ByteCursor c, (int Major, int Minor) v)
    {
        int transitionCount = CheckedCount(c, 4);
        var transitions = new List<uint>(transitionCount);
        for (int i = 0; i < transitionCount; i++) transitions.Add(ReadTransition(c, v));
        int indexCount = CheckedCount(c, 4);
        c.Skip(4L * indexCount);
        if (!AtLeast(v, 5, 2)) throw new AssetFormatException("animator states before unity 5.2 are not supported");
        int blendTrees = CheckedCount(c, 4);
        for (int i = 0; i < blendTrees; i++) SkipBlendTree(c, v);
        uint name = c.ReadUInt32();
        if (AtLeast(v, 4, 3)) c.ReadUInt32();
        if (AtLeast(v, 5, 0)) c.ReadUInt32();
        c.ReadUInt32();
        if (AtLeast(v, 5, 1)) c.Skip(12);
        if (AtLeast(v, 2017, 2)) c.ReadUInt32();
        float speed = ReadFloat(c);
        if (AtLeast(v, 4, 1)) ReadFloat(c);
        c.ReadBool();
        if (AtLeast(v, 5, 0)) c.ReadBool();
        bool loop = c.ReadBool();
        if (AtLeast(v, 4, 1)) c.ReadBool();
        c.Align4();
        return new RawState(name, speed, loop, blendTrees, transitions);
    }

    private static uint ReadTransition(ByteCursor c, (int Major, int Minor) v)
    {
        int conditions = CheckedCount(c, ConditionSize);
        c.Skip((long)ConditionSize * conditions);
        uint destination = c.ReadUInt32();
        uint fullPath = 0;
        if (AtLeast(v, 5, 0)) fullPath = c.ReadUInt32();
        c.ReadUInt32();
        c.ReadUInt32();
        c.Skip(8);
        if (AtLeast(v, 5, 0))
        {
            c.Skip(4);
            c.ReadBool();
            c.ReadBool();
            c.Align4();
            c.ReadInt32();
            c.ReadBool();
        }
        else
        {
            c.ReadBool();
        }
        if (AtLeast(v, 4, 5)) c.ReadBool();
        c.Align4();
        return fullPath != 0 ? fullPath : destination;
    }

    private static void SkipSelector(ByteCursor c)
    {
        int transitions = CheckedCount(c, 4);
        for (int i = 0; i < transitions; i++)
        {
            c.ReadUInt32();
            int conditions = CheckedCount(c, ConditionSize);
            c.Skip((long)ConditionSize * conditions);
        }
        c.ReadUInt32();
        c.ReadBool();
        c.Align4();
    }

    private static void SkipBlendTree(ByteCursor c, (int Major, int Minor) v)
    {
        int nodes = CheckedCount(c, 4);
        for (int i = 0; i < nodes; i++) SkipBlendNode(c, v);
    }

    private static void SkipBlendNode(ByteCursor c, (int Major, int Minor) v)
    {
        if (AtLeast(v, 4, 1)) c.ReadUInt32();
        c.ReadUInt32();
        if (AtLeast(v, 4, 1)) c.ReadUInt32();
        SkipUInt32Array(c);
        if (AtLeast(v, 4, 1))
        {
            SkipFloatArray(c);
            SkipVector2Array(c);
            SkipFloatArray(c);
            SkipVector2Array(c);
            SkipFloatArray(c);
            int neighbours = CheckedCount(c, 4);
            for (int i = 0; i < neighbours; i++) SkipUInt32Array(c);
        }
        if (AtLeast(v, 5, 0))
        {
            SkipUInt32Array(c);
            c.ReadBool();
            c.Align4();
        }
        c.ReadUInt32();
        if (v.Major == 4 && v.Minor >= 5) c.ReadUInt32();
        ReadFloat(c);
        if (AtLeast(v, 4, 1))
        {
            ReadFloat(c);
            c.ReadBool();
            c.Align4();
        }
    }

    private static List<(uint Id, uint Type)> ReadValueConstants(ByteCursor c, (int Major, int Minor) v)
    {
        int count = CheckedCount(c, 12);
        var values = new List<(uint, uint)>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = c.ReadUInt32();
            if (!AtLeast(v, 5, 5)) c.ReadUInt32();
            uint type = c.ReadUInt32();
            c.ReadUInt32();
            values.Add((id, type));
        }
        return values;
    }

    private static void SkipValueArray(ByteCursor c, (int Major, int Minor) v)
    {
        if (!AtLeast(v, 5, 5))
        {
            SkipBoolArray(c);
            c.Align4();
            SkipInt32Array(c);
            SkipFloatArray(c);
        }
        if (!AtLeast(v, 4, 3))
        {
            SkipVector4Array(c);
            return;
        }
        int positions = CheckedCount(c, 12);
        c.Skip((long)(AtLeast(v, 5, 4) ? 12 : 16) * positions);
        SkipVector4Array(c);
        int scales = CheckedCount(c, 12);
        c.Skip((long)(AtLeast(v, 5, 4) ? 12 : 16) * scales);
        if (AtLeast(v, 5, 5))
        {
            SkipFloatArray(c);
            SkipInt32Array(c);
            SkipBoolArray(c);
            c.Align4();
        }
    }

    private static string ParameterType(uint type) => type switch
    {
        1 => "float",
        3 => "int",
        4 => "bool",
        9 => "trigger",
        _ => $"type {type}",
    };

    private static bool AtLeast((int Major, int Minor) version, int major, int minor) =>
        version.Major > major || (version.Major == major && version.Minor >= minor);

    private static float ReadFloat(ByteCursor c) => BitConverter.Int32BitsToSingle(c.ReadInt32());

    private static int CheckedCount(ByteCursor c, int minimumRecordSize)
    {
        int count = c.ReadInt32();
        if (count < 0 || (long)count * minimumRecordSize > c.Remaining)
            throw new AssetFormatException($"animator count {count} is out of range");
        return count;
    }

    private static void SkipInt32Array(ByteCursor c) => c.Skip(4L * CheckedCount(c, 4));

    private static void SkipUInt32Array(ByteCursor c) => c.Skip(4L * CheckedCount(c, 4));

    private static void SkipFloatArray(ByteCursor c) => c.Skip(4L * CheckedCount(c, 4));

    private static void SkipVector2Array(ByteCursor c) => c.Skip(8L * CheckedCount(c, 8));

    private static void SkipVector4Array(ByteCursor c) => c.Skip(16L * CheckedCount(c, 16));

    private static void SkipBoolArray(ByteCursor c) => c.Skip(CheckedCount(c, 1));
}
