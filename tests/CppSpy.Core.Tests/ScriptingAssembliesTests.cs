using System.Text;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class ScriptingAssembliesTests
{
    private const string Json = "{\"names\":[\"UnityEngine.dll\",\"Assembly-CSharp.dll\"],\"types\":[2,16]}";

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void NewAssemblyIsAppendedToBothArrays()
    {
        var result = ScriptingAssemblies.AddAssembly(Bytes(Json), "CppSpyScripts.dll");

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(
            "{\"names\":[\"UnityEngine.dll\",\"Assembly-CSharp.dll\",\"CppSpyScripts.dll\"],\"types\":[2,16,16]}",
            Encoding.UTF8.GetString(result.Value!));
    }

    [Fact]
    public void AssemblyAlreadyListedIsRefused()
    {
        var result = ScriptingAssemblies.AddAssembly(Bytes(Json), "Assembly-CSharp.dll");

        Assert.False(result.IsOk);
        Assert.Contains("already listed", result.Error);
    }

    [Fact]
    public void NameWithoutDllExtensionIsRefused()
    {
        Assert.False(ScriptingAssemblies.AddAssembly(Bytes(Json), "CppSpyScripts").IsOk);
        Assert.False(ScriptingAssemblies.AddAssembly(Bytes(Json), "").IsOk);
    }

    [Fact]
    public void MismatchedArrayLengthsAreRefused()
    {
        var result = ScriptingAssemblies.AddAssembly(Bytes("{\"names\":[\"a.dll\"],\"types\":[2,16]}"), "b.dll");

        Assert.False(result.IsOk);
        Assert.Contains("different lengths", result.Error);
    }

    [Fact]
    public void MissingArraysAreRefused()
    {
        var result = ScriptingAssemblies.AddAssembly(Bytes("{\"names\":[\"a.dll\"]}"), "b.dll");

        Assert.False(result.IsOk);
        Assert.Contains("no names and types", result.Error);
    }

    [Fact]
    public void InvalidJsonIsRefused()
    {
        var result = ScriptingAssemblies.AddAssembly(Bytes("{\"names\":["), "b.dll");

        Assert.False(result.IsOk);
        Assert.Contains("not valid json", result.Error);
    }
}
