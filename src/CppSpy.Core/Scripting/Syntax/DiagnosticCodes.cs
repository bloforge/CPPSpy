namespace CppSpy.Core.Scripting.Syntax;

internal static class DiagnosticCodes
{
    public const string UnexpectedCharacter = "SYN001";
    public const string UnterminatedString = "SYN002";
    public const string InvalidCharacterLiteral = "SYN003";
    public const string UnterminatedComment = "SYN004";
    public const string UnrecognizedEscape = "SYN005";
    public const string IntegerTooLarge = "SYN006";
    public const string InvalidNumericLiteral = "SYN007";
    public const string UnterminatedInterpolation = "SYN008";
    public const string InvalidInterpolation = "SYN009";
    public const string ExpectedToken = "SYN010";
    public const string ExpectedIdentifier = "SYN011";
    public const string ExpectedExpression = "SYN012";
    public const string ExpectedType = "SYN013";
    public const string ExpectedMember = "SYN014";
    public const string UnexpectedToken = "SYN015";
    public const string NotSupported = "SYN016";
    public const string InvalidStatement = "SYN017";
    public const string ExpectedStatementAfterElse = "SYN018";
    public const string InvalidAlignment = "SYN020";
    public const string MissingTryBody = "SYN021";
    public const string NestedTooDeeply = "SYN022";
}
