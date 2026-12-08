using System.IO;
using System.Text;

namespace CppSpy.App.Services;

public static class CrashLog
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CPPSpy", "crash.log");

    public static string Write(string source, Exception exception)
    {
        string text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {source}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}";
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, text, new UTF8Encoding(false));
            }
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
        }
        return text;
    }
}
