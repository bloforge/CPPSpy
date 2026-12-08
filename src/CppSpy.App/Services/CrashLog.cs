using System.IO;
using System.Text;

namespace CppSpy.App.Services;

public static class CrashLog
{
    private const int MaxBytes = 1024 * 1024;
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
                var bytes = new UTF8Encoding(false).GetBytes(text);
                if (bytes.Length > MaxBytes) bytes = bytes[..MaxBytes];
                Trim(bytes.Length);
                using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write);
                stream.Write(bytes);
            }
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
        }
        return text;
    }

    private static void Trim(int incoming)
    {
        if (!File.Exists(FilePath) || new FileInfo(FilePath).Length + incoming <= MaxBytes) return;
        byte[] existing = File.ReadAllBytes(FilePath);
        int start = Math.Max(0, existing.Length - MaxBytes / 2);
        File.WriteAllBytes(FilePath, existing[start..]);
    }
}
