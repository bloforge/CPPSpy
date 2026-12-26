using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CppSpy.Core.Manifest;

internal sealed record AxmlNamespace(string Prefix, string Uri);

internal sealed record AxmlAttribute(string Prefix, string Namespace, string Name, string Value);

internal sealed class AxmlElement(string name)
{
    public string Name { get; } = name;

    public string Prefix { get; init; } = string.Empty;

    public string Namespace { get; init; } = string.Empty;

    public List<AxmlAttribute> Attributes { get; } = [];

    public List<AxmlElement> Children { get; } = [];

    public string Text { get; set; } = string.Empty;
}

internal sealed record AxmlDocument(IReadOnlyList<AxmlNamespace> Namespaces, AxmlElement Root);

internal static class AxmlDecoder
{
    private const ushort XmlChunk = 0x0003;
    private const ushort StringPoolChunk = 0x0001;
    private const ushort StartNamespaceChunk = 0x0100;
    private const ushort EndNamespaceChunk = 0x0101;
    private const ushort StartElementChunk = 0x0102;
    private const ushort EndElementChunk = 0x0103;
    private const ushort CDataChunk = 0x0104;
    private const ushort ResourceMapChunk = 0x0180;
    private const uint NoIndex = 0xFFFFFFFF;
    private const uint Utf8Flag = 0x100;
    private const int NodeHeaderSize = 16;
    private const int StringPoolHeaderSize = 28;
    private const int MinAttributeSize = 20;
    private const int MaxDepth = 256;

    public static Result<AxmlDocument> Decode(byte[] data)
    {
        try
        {
            return Result<AxmlDocument>.Ok(Parse(data));
        }
        catch (FormatError error)
        {
            return Result<AxmlDocument>.Fail(error.Message);
        }
    }

    private static AxmlDocument Parse(byte[] data)
    {
        if (data.Length < 8) throw new FormatError("manifest is too short");
        if (U16(data, 0) != XmlChunk) throw new FormatError("manifest is not binary xml");
        long fileSize = U32(data, 4);
        if (fileSize < 8 || fileSize > data.Length) throw new FormatError("manifest is truncated");
        long pos = U16(data, 2);
        if (pos < 8 || pos > fileSize) throw new FormatError("manifest header is out of range");

        string[] strings = [];
        uint[] resourceIds = [];
        var namespaces = new List<AxmlNamespace>();
        var stack = new Stack<AxmlElement>();
        AxmlElement? root = null;
        while (pos < fileSize)
        {
            if (pos + 8 > fileSize) throw new FormatError("xml chunk header is truncated");
            ushort type = U16(data, pos);
            long headerSize = U16(data, pos + 2);
            long size = U32(data, pos + 4);
            if (headerSize < 8 || size < headerSize || pos + size > fileSize) throw new FormatError("xml chunk is out of range");
            switch (type)
            {
                case StringPoolChunk:
                    strings = ReadStrings(data, pos, size, headerSize);
                    break;
                case ResourceMapChunk:
                    resourceIds = ReadResourceIds(data, pos, size, headerSize);
                    break;
                case StartNamespaceChunk:
                    Need(headerSize >= NodeHeaderSize && size >= headerSize + 8, "namespace chunk is too small");
                    namespaces.Add(new AxmlNamespace(Str(strings, U32(data, pos + headerSize)), Str(strings, U32(data, pos + headerSize + 4))));
                    break;
                case StartElementChunk:
                    if (stack.Count >= MaxDepth) throw new FormatError("manifest is nested too deeply");
                    var element = StartElement(data, pos, size, headerSize, strings, resourceIds, namespaces);
                    if (stack.Count == 0)
                    {
                        if (root is not null) throw new FormatError("manifest has more than one root element");
                        root = element;
                    }
                    else
                    {
                        stack.Peek().Children.Add(element);
                    }
                    stack.Push(element);
                    break;
                case EndElementChunk:
                    if (stack.Count == 0) throw new FormatError("manifest closes an element that is not open");
                    stack.Pop();
                    break;
                case CDataChunk:
                    Need(headerSize >= NodeHeaderSize && size >= headerSize + 8, "text chunk is too small");
                    if (stack.Count > 0) stack.Peek().Text += Str(strings, U32(data, pos + headerSize));
                    break;
            }
            pos += size;
        }
        if (root is null) throw new FormatError("manifest has no root element");
        if (stack.Count != 0) throw new FormatError("manifest elements are not closed");
        return new AxmlDocument(namespaces, root);
    }

    private static AxmlElement StartElement(byte[] data, long pos, long size, long headerSize, string[] strings, uint[] resourceIds, List<AxmlNamespace> namespaces)
    {
        Need(headerSize >= NodeHeaderSize && size >= headerSize + 20, "element chunk is too small");
        long ext = pos + headerSize;
        string elementUri = Str(strings, U32(data, ext));
        var element = new AxmlElement(Str(strings, U32(data, ext + 4)))
        {
            Namespace = elementUri,
            Prefix = PrefixOf(elementUri, namespaces),
        };
        long attributeStart = U16(data, ext + 8);
        long attributeSize = U16(data, ext + 10);
        long attributeCount = U16(data, ext + 12);
        if (attributeCount == 0) return element;
        Need(attributeSize >= MinAttributeSize, "attribute size is out of range");
        long first = ext + attributeStart;
        Need(first >= pos && attributeStart >= 0 && first + attributeCount * attributeSize <= pos + size, "attribute list is out of range");
        for (long i = 0; i < attributeCount; i++)
        {
            long at = first + i * attributeSize;
            uint ns = U32(data, at);
            uint nameIndex = U32(data, at + 4);
            uint raw = U32(data, at + 8);
            byte dataType = data[at + 15];
            uint value = U32(data, at + 16);
            string uri = ns == NoIndex ? string.Empty : Str(strings, ns);
            string prefix = PrefixOf(uri, namespaces);
            string text = raw != NoIndex ? Str(strings, raw) : Typed(dataType, value, strings);
            element.Attributes.Add(new AxmlAttribute(prefix, uri, AttributeName(strings, resourceIds, nameIndex), text));
        }
        return element;
    }

    private static string PrefixOf(string uri, List<AxmlNamespace> namespaces) =>
        uri.Length == 0 ? string.Empty : namespaces.LastOrDefault(n => n.Uri == uri)?.Prefix ?? string.Empty;

    private static string AttributeName(string[] strings, uint[] resourceIds, uint index)
    {
        string name = Str(strings, index);
        if (name.Length > 0 || index >= resourceIds.Length) return name;
        uint id = resourceIds[index];
        return id switch
        {
            0x01010000 => "theme",
            0x01010001 => "label",
            0x01010002 => "icon",
            0x01010003 => "name",
            0x01010006 => "permission",
            0x01010007 => "readPermission",
            0x01010008 => "writePermission",
            0x01010009 => "protectionLevel",
            0x0101000B => "sharedUserId",
            0x0101000C => "hasCode",
            0x0101000D => "persistent",
            0x0101000E => "enabled",
            0x0101000F => "debuggable",
            0x01010010 => "exported",
            0x01010011 => "process",
            0x01010012 => "taskAffinity",
            0x01010017 => "excludeFromRecents",
            0x01010018 => "authorities",
            0x0101001B => "grantUriPermissions",
            0x0101001C => "priority",
            0x0101001D => "launchMode",
            0x0101001E => "screenOrientation",
            0x0101001F => "configChanges",
            0x01010024 => "value",
            0x01010025 => "resource",
            0x01010026 => "mimeType",
            0x01010027 => "scheme",
            0x01010028 => "host",
            0x01010029 => "port",
            0x0101002A => "path",
            0x0101002B => "pathPrefix",
            0x0101002C => "pathPattern",
            0x0101020C => "minSdkVersion",
            0x0101021B => "versionCode",
            0x0101021C => "versionName",
            0x01010270 => "targetSdkVersion",
            0x01010271 => "maxSdkVersion",
            0x01010280 => "allowBackup",
            0x01010281 => "glEsVersion",
            0x0101028E => "required",
            0x010102B7 => "installLocation",
            0x010102D3 => "hardwareAccelerated",
            0x0101035A => "largeHeap",
            0x010103AF => "supportsRtl",
            0x010103F4 => "isGame",
            0x010104EA => "extractNativeLibs",
            0x010104EC => "usesCleartextTraffic",
            0x010104F6 => "resizeableActivity",
            0x01010527 => "networkSecurityConfig",
            0x0101052C => "roundIcon",
            0x01010572 => "compileSdkVersion",
            0x01010573 => "compileSdkVersionCodename",
            0x0101057A => "appComponentFactory",
            _ => "attr_" + id.ToString("x8", CultureInfo.InvariantCulture),
        };
    }

    private static uint[] ReadResourceIds(byte[] data, long pos, long size, long headerSize)
    {
        var ids = new uint[(size - headerSize) / 4];
        for (long i = 0; i < ids.Length; i++) ids[i] = U32(data, pos + headerSize + i * 4);
        return ids;
    }

    private static string Typed(byte dataType, uint data, string[] strings) => dataType switch
    {
        0x00 => string.Empty,
        0x01 or 0x07 when data == 0 => "@null",
        0x01 or 0x07 => "@0x" + data.ToString("x8", CultureInfo.InvariantCulture),
        0x02 or 0x08 => "?0x" + data.ToString("x8", CultureInfo.InvariantCulture),
        0x03 => Str(strings, data),
        0x04 => BitConverter.Int32BitsToSingle((int)data).ToString("R", CultureInfo.InvariantCulture),
        0x05 => Complex(data, 1) + (data & 0xF) switch { 0 => "px", 1 => "dp", 2 => "sp", 3 => "pt", 4 => "in", 5 => "mm", _ => string.Empty },
        0x06 => Complex(data, 100) + ((data & 0xF) == 1 ? "%p" : "%"),
        0x10 => ((int)data).ToString(CultureInfo.InvariantCulture),
        0x12 => data != 0 ? "true" : "false",
        0x1C or 0x1E => "#" + data.ToString("x8", CultureInfo.InvariantCulture),
        0x1D or 0x1F => "#" + (data & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture),
        _ => "0x" + data.ToString("x8", CultureInfo.InvariantCulture),
    };

    private static string Complex(uint data, float multiplier)
    {
        float scale = ((data >> 4) & 3) switch { 0 => 1f / (1 << 8), 1 => 1f / (1 << 15), 2 => 1f / (1 << 23), _ => 1f / (1L << 31) };
        return ((int)(data & 0xFFFFFF00) * scale * multiplier).ToString(CultureInfo.InvariantCulture);
    }

    private static string[] ReadStrings(byte[] data, long pos, long size, long headerSize)
    {
        Need(headerSize >= StringPoolHeaderSize, "string pool header is too small");
        long count = U32(data, pos + 8);
        bool utf8 = (U32(data, pos + 16) & Utf8Flag) != 0;
        long stringsStart = U32(data, pos + 20);
        Need(count * 4 <= size - headerSize, "string pool count is out of range");
        var result = new string[count];
        long end = pos + size;
        for (long i = 0; i < count; i++)
        {
            long at = pos + headerSize + i * 4;
            long textAt = pos + stringsStart + U32(data, at);
            Need(textAt >= pos && textAt < end, "string offset is out of range");
            result[i] = utf8 ? ReadUtf8(data, textAt, end) : ReadUtf16(data, textAt, end);
        }
        return result;
    }

    private static string ReadUtf8(byte[] data, long at, long end)
    {
        ReadLength8(data, ref at, end);
        long byteCount = ReadLength8(data, ref at, end);
        Need(byteCount <= end - at, "string runs past the pool");
        return Encoding.UTF8.GetString(data, (int)at, (int)byteCount);
    }

    private static string ReadUtf16(byte[] data, long at, long end)
    {
        Need(at + 2 <= end, "string runs past the pool");
        long length = U16(data, at);
        at += 2;
        if ((length & 0x8000) != 0)
        {
            Need(at + 2 <= end, "string runs past the pool");
            length = ((length & 0x7FFF) << 16) | U16(data, at);
            at += 2;
        }
        Need(length * 2 <= end - at, "string runs past the pool");
        return Encoding.Unicode.GetString(data, (int)at, (int)(length * 2));
    }

    private static long ReadLength8(byte[] data, ref long at, long end)
    {
        Need(at + 1 <= end, "string runs past the pool");
        long first = data[at];
        if ((first & 0x80) == 0)
        {
            at += 1;
            return first;
        }
        Need(at + 2 <= end, "string runs past the pool");
        long value = ((first & 0x7F) << 8) | data[at + 1];
        at += 2;
        return value;
    }

    private static string Str(string[] strings, uint index)
    {
        if (index == NoIndex) return string.Empty;
        if (index >= strings.Length) throw new FormatError("string index is out of range");
        return strings[index];
    }

    private static ushort U16(byte[] data, long at)
    {
        Need(at >= 0 && at + 2 <= data.Length, "manifest is truncated");
        return BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((int)at, 2));
    }

    private static uint U32(byte[] data, long at)
    {
        Need(at >= 0 && at + 4 <= data.Length, "manifest is truncated");
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)at, 4));
    }

    private static void Need(bool condition, string message)
    {
        if (!condition) throw new FormatError(message);
    }

    private sealed class FormatError(string message) : Exception(message);
}
