namespace CppSpy.Core.Analysis;

public sealed record EndpointHit(string Endpoint, string Kind, string Where, IReadOnlyList<string> UsedBy);
