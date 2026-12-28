namespace CppSpy.Core.Il2Cpp;

internal readonly record struct AttributeTarget(
    string Name,
    bool IsType = false,
    bool IsField = false,
    bool IsMethod = false,
    bool IsStatic = false,
    bool IsPublic = false,
    bool InGeneratedType = false,
    bool InStaticClass = false,
    bool IsScriptableObject = false,
    bool HasIndexer = false);
