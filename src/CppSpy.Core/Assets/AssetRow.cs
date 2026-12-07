namespace CppSpy.Core.Assets;

public sealed record AssetRow(string File, SerializedFile Serialized, SerializedObject Object, string TypeName, string Name, MonoScriptInfo? Script = null)
{
    public string ScriptName => Script?.ClassName ?? "";
}
