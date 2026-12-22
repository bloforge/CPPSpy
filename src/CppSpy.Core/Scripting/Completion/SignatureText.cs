namespace CppSpy.Core.Scripting.Completion;

public static class SignatureText
{
    public static (string Before, string Current, string After) Split(string signature, int argument)
    {
        int open = signature.IndexOf('('), close = signature.LastIndexOf(')');
        if (open < 0 || close <= open + 1) return (signature, "", "");
        int start = open + 1, depth = 0, index = 0;
        for (int i = start; i <= close; i++)
        {
            char character = signature[i];
            if (character is '<' or '[' or '(') depth++;
            else if (character is '>' or ']') depth--;
            if (i != close && (character != ',' || depth != 0)) continue;
            if (index == argument) return (signature[..start], signature[start..i], signature[i..]);
            index++;
            start = Math.Min(i + 2, close);
        }
        return (signature, "", "");
    }
}
