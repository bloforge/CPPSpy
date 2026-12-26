using System.IO;
using System.Text;
using System.Xml;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Manifest;

public static class ManifestXml
{
    public const string ManifestEntry = "AndroidManifest.xml";
    public const string BundleManifestEntry = "base/manifest/AndroidManifest.xml";
    private static readonly byte[] BinaryXmlStart = [0x03, 0x00, 0x08, 0x00];

    public static bool IsBinary(ReadOnlySpan<byte> data) => data.StartsWith(BinaryXmlStart);

    public static Result<string> Format(byte[] axml)
    {
        var decoded = AxmlDecoder.Decode(axml);
        if (!decoded.IsOk) return Result<string>.Fail(decoded.Error!);
        return Write(decoded.Value!);
    }

    public static Result<string> FromArchive(string archivePath)
    {
        var bytes = ReadBinary(archivePath);
        return bytes.IsOk ? Format(bytes.Value!) : Result<string>.Fail(bytes.Error!);
    }

    public static Result<byte[]> ReadBinary(string archivePath)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<byte[]>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var names = archive.FileNames();
        string? entry = names.Contains(ManifestEntry) ? ManifestEntry : names.Contains(BundleManifestEntry) ? BundleManifestEntry : SplitManifest(archive, names);
        if (entry is null) return Result<byte[]>.Fail($"no {ManifestEntry} in {PathDisplay.Mask(archivePath)}");
        var read = archive.Read(entry);
        if (!read.IsOk) return Result<byte[]>.Fail(read.Error!);
        var bytes = read.Value!;
        if (!IsBinary(bytes) && entry == BundleManifestEntry) return Result<byte[]>.Fail("the aab manifest is protobuf, so it cannot be shown");
        if (!IsBinary(bytes)) return Result<byte[]>.Fail($"{entry} is not binary xml, so it cannot be shown");
        return Result<byte[]>.Ok(bytes);
    }

    private static string? SplitManifest(ApkArchive archive, IReadOnlyList<string> names)
    {
        var splits = names.Where(name => name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) && name.Count(c => c == '/') <= 1)
            .OrderBy(SplitRank)
            .ThenBy(name => name, StringComparer.Ordinal);
        foreach (var split in splits)
        {
            string entry = split + "/" + ManifestEntry;
            if (archive.EntryLength(entry) is not null) return entry;
        }
        return null;
    }

    private static int SplitRank(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        if (name.Equals("base.apk", StringComparison.OrdinalIgnoreCase) || name.Equals("base-master.apk", StringComparison.OrdinalIgnoreCase)) return 0;
        return name.StartsWith("config.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("split_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("base-", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
    }

    private static Result<string> Write(AxmlDocument document)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "    ",
            NewLineChars = "\n",
            Encoding = new UTF8Encoding(false),
        };
        using var stream = new MemoryStream();
        try
        {
            using (var writer = XmlWriter.Create(stream, settings))
            {
                writer.WriteStartDocument();
                WriteElement(writer, document.Root, document.Namespaces);
                writer.WriteEndDocument();
            }
            return Result<string>.Ok(Encoding.UTF8.GetString(stream.ToArray()));
        }
        catch (ArgumentException)
        {
            return Result<string>.Fail("manifest has characters that XML cannot hold");
        }
        catch (XmlException)
        {
            return Result<string>.Fail("manifest repeats an attribute, so it cannot be shown as xml");
        }
    }

    private static void WriteElement(XmlWriter writer, AxmlElement element, IReadOnlyList<AxmlNamespace>? namespaces)
    {
        if (element.Prefix.Length == 0) writer.WriteStartElement(element.Name);
        else writer.WriteStartElement(element.Prefix, element.Name, element.Namespace);
        if (namespaces is not null)
            foreach (var declared in namespaces.DistinctBy(n => n.Prefix, StringComparer.Ordinal))
            {
                if (declared.Prefix.Length == 0) writer.WriteAttributeString("xmlns", declared.Uri);
                else writer.WriteAttributeString("xmlns", declared.Prefix, null, declared.Uri);
            }
        foreach (var attribute in element.Attributes)
        {
            if (attribute.Prefix.Length == 0) writer.WriteAttributeString(attribute.Name, attribute.Value);
            else writer.WriteAttributeString(attribute.Prefix, attribute.Name, attribute.Namespace, attribute.Value);
        }
        if (element.Text.Length > 0) writer.WriteString(element.Text);
        foreach (var child in element.Children) WriteElement(writer, child, null);
        writer.WriteEndElement();
    }
}
