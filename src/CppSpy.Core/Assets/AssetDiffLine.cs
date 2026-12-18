namespace CppSpy.Core.Assets;

public sealed record AssetDiffLine(AssetDiffStatus Status, string TypeName, string Name, string LeftFile, long? LeftPathId, long LeftSize, string RightFile, long? RightPathId, long RightSize);
