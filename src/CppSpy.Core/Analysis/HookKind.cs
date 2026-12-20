using System.Text.Json.Serialization;

namespace CppSpy.Core.Analysis;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HookKind { Method, Custom, Property, Field, Script, Literal, Code, Calls, Callbacks, Scale, Argument, CSharp }
