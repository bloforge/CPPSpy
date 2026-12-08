using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App;

public partial class MainWindow
{
    private void OpenClassOfScript(MonoScriptInfo script)
    {
        if (_ws?.Il2Cpp is not { } program)
        {
            StatusState.Text = "no il2cpp metadata is loaded, so classes cannot be opened";
            return;
        }
        var typeDef = MonoBehaviourReader.FindTypeDef(program, script.AssemblyName, script.Namespace, script.ClassName);
        if (!typeDef.IsOk)
        {
            StatusState.Text = $"{script.ClassName} is not in this build";
            return;
        }
        OpenType(typeDef.Value);
    }

    private async Task FindAssetsForTypeAsync(object? tag)
    {
        if (_ws is null || _ws.Il2Cpp is not { } program) return;
        if (tag is LiteralTag literal)
        {
            await FindAssetsForLiteralAsync(literal.Index);
            return;
        }
        int typeDef = tag switch
        {
            TypeTag type => type.TypeDef,
            ScriptTag script => script.TypeDef,
            _ => -1,
        };
        if (typeDef < 0) return;
        var info = program.Types[typeDef];
        if (info.DeclaringIndex >= 0 || info.ImageIndex < 0)
        {
            StatusState.Text = "nested classes have no script object in the assets";
            return;
        }
        var target = ScriptLinks.ScriptOf(info.Name, info.Namespace, program.Images[info.ImageIndex].Name);
        var workspace = _ws;
        var loaded = await LoadAssetsAsync();
        if (loaded is null || workspace != _ws) return;
        OpenAssetBrowser(loaded, target);
    }
}
