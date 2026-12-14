using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class BinaryNinjaScriptTests
{
    private const int TableCount = 31;

    [Fact]
    public void MethodsBecomeFunctionSymbols()
    {
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
            Functions = [new Function { Addr = 0x1234, Size = 4, Name = "Player_Update", Il2CppMethod = 0 }],
        };
        var metadata = MetadataParser.Parse(EmptyMetadata()).Unwrap();
        var registration = new Il2CppRegistration { Modules = [] };
        var reader = new PtrReader(image);
        image.Il2Cpp = new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [],
            Types = [],
            Methods = [],
        };

        string script = Il2CppExporter.BinaryNinjaScript(image);

        Assert.Contains("f(0x1234, \"Player_Update\")\n", script.ReplaceLineEndings("\n"));
        Assert.Contains("bv.define_user_symbol(Symbol(SymbolType.FunctionSymbol, base + a, name))", script);
    }

    private static byte[] EmptyMetadata()
    {
        int headerSize = 8 + TableCount * 8;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MetadataParser.Sanity);
            writer.Write(31);
            for (int table = 0; table < TableCount; table++)
            {
                writer.Write(headerSize);
                writer.Write(0);
            }
        }
        return stream.ToArray();
    }
}
